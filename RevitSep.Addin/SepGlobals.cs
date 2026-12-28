using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitSep.Protocol;

namespace RevitSep.Addin
{
    public class SepGlobals
    {
        public UIApplication UiApp { get; set; }
        public Application App { get; set; }
        public UIDocument UiDoc { get; set; }
        public Document Doc { get; set; }
        public SepHelpers Sep { get; set; }
    }

    public class SepRayHit
    {
        public string LinkName { get; set; }
        public string Category { get; set; }
        public string ElementName { get; set; }
        public string ElementId { get; set; }
        public double StartXmm { get; set; }
        public double StartYmm { get; set; }
        public double StartZmm { get; set; }
        public double EndXmm { get; set; }
        public double EndYmm { get; set; }
        public double EndZmm { get; set; }
    }

    /// <summary>
    /// Built-in C# SDK helpers available as 'Sep.*' inside every SEP Roslyn script.
    /// Eliminates repetitive Revit API boilerplate (units, linked ray-casting, 3D PNG preview, DWG parsing).
    /// </summary>
    public class SepHelpers
    {
        private readonly UIApplication _uiapp;
        private readonly Document _doc;

        public List<string> Logs { get; } = new List<string>();

        public SepHelpers(UIApplication uiapp, Document doc)
        {
            _uiapp = uiapp;
            _doc = doc;
        }

        public double MM(double millimeters) => millimeters / 304.8;
        public double ToMM(double feet) => feet * 304.8;

        public void Log(string message)
        {
            if (message != null) Logs.Add(message);
        }

        public List<RevitLinkInstance> GetLinks(string nameContains = null)
        {
            if (_doc == null) return new List<RevitLinkInstance>();
            return new FilteredElementCollector(_doc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .Where(l => l.GetLinkDocument() != null &&
                            (string.IsNullOrEmpty(nameContains) ||
                             l.Name.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) >= 0))
                .ToList();
        }

        /// <summary>
        /// Exact solid ray-cast against elements in linked models (accounting for GetTotalTransform).
        /// </summary>
        public List<SepRayHit> RayCastLinks(XYZ startHost, XYZ endHost, string linkNameContains = null, params BuiltInCategory[] categories)
        {
            var hits = new List<SepRayHit>();
            if (_doc == null) return hits;

            var cats = (categories != null && categories.Length > 0)
                ? categories
                : new[] { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns };

            var catFilter = new ElementMulticategoryFilter(cats);
            var opt = new Options { DetailLevel = ViewDetailLevel.Fine };
            var sco = new SolidCurveIntersectionOptions();

            foreach (var link in GetLinks(linkNameContains))
            {
                var ldoc = link.GetLinkDocument();
                var tf = link.GetTotalTransform();
                var inv = tf.Inverse;

                var p0L = inv.OfPoint(startHost);
                var p1L = inv.OfPoint(endHost);
                var rayLink = Line.CreateBound(p0L, p1L);

                double minX = Math.Min(p0L.X, p1L.X) - 0.5, maxX = Math.Max(p0L.X, p1L.X) + 0.5;
                double minY = Math.Min(p0L.Y, p1L.Y) - 0.5, maxY = Math.Max(p0L.Y, p1L.Y) + 0.5;
                double minZ = Math.Min(p0L.Z, p1L.Z) - 0.5, maxZ = Math.Max(p0L.Z, p1L.Z) + 0.5;
                var ol = new Outline(new XYZ(minX, minY, minZ), new XYZ(maxX, maxY, maxZ));

                var candidates = new FilteredElementCollector(ldoc)
                    .WherePasses(catFilter)
                    .WherePasses(new BoundingBoxIntersectsFilter(ol))
                    .WhereElementIsNotElementType()
                    .ToElements();

                foreach (var el in candidates)
                {
                    var ge = el.get_Geometry(opt);
                    if (ge == null) continue;
                    foreach (GeometryObject go in ge)
                    {
                        if (go is Solid s && s.Volume > 1e-6)
                            TestSolid(s, rayLink, sco, tf, link.Name, el, hits);
                        else if (go is GeometryInstance gi)
                        {
                            foreach (GeometryObject g2 in gi.GetInstanceGeometry())
                                if (g2 is Solid s2 && s2.Volume > 1e-6)
                                    TestSolid(s2, rayLink, sco, tf, link.Name, el, hits);
                        }
                    }
                }
            }

            return hits;
        }

        private static void TestSolid(Solid s, Curve rayLink, SolidCurveIntersectionOptions sco, Transform tf, string linkName, Element el, List<SepRayHit> hits)
        {
            try
            {
                var res = s.IntersectWithCurve(rayLink, sco);
                if (res == null || res.SegmentCount == 0) return;
                for (int i = 0; i < res.SegmentCount; i++)
                {
                    var seg = res.GetCurveSegment(i);
                    var a = tf.OfPoint(seg.GetEndPoint(0));
                    var b = tf.OfPoint(seg.GetEndPoint(1));
                    hits.Add(new SepRayHit
                    {
                        LinkName = linkName,
                        Category = el.Category?.Name,
                        ElementName = el.Name,
                        ElementId = el.Id.ToString(),
                        StartXmm = Math.Round(a.X * 304.8, 1),
                        StartYmm = Math.Round(a.Y * 304.8, 1),
                        StartZmm = Math.Round(a.Z * 304.8, 1),
                        EndXmm = Math.Round(b.X * 304.8, 1),
                        EndYmm = Math.Round(b.Y * 304.8, 1),
                        EndZmm = Math.Round(b.Z * 304.8, 1)
                    });
                }
            }
            catch { }
        }

        /// <summary>
        /// Exports a clean 3D PNG preview inside a rolled-back transaction (leaves zero temporary views in model).
        /// </summary>
        public string Capture3DPreview(string outputPrefix, BoundingBoxXYZ sectionBox, XYZ eye, XYZ target, int pixelSize = 1200, DisplayStyle style = DisplayStyle.ShadingWithEdges)
        {
            if (_doc == null) throw new InvalidOperationException("No active document for preview export.");

            string outDir = Path.GetDirectoryName(outputPrefix);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
            string baseName = Path.GetFileName(outputPrefix);

            using (var tx = new Transaction(_doc, "SEP Temp 3D Preview"))
            {
                tx.Start();
                var vft = new FilteredElementCollector(_doc)
                    .OfClass(typeof(ViewFamilyType))
                    .Cast<ViewFamilyType>()
                    .First(x => x.ViewFamily == ViewFamily.ThreeDimensional);

                var v3d = View3D.CreateIsometric(_doc, vft.Id);
                v3d.DetailLevel = ViewDetailLevel.Fine;
                v3d.DisplayStyle = style;
                v3d.AreAnnotationCategoriesHidden = true;

                if (sectionBox != null) v3d.SetSectionBox(sectionBox);

                if (eye != null && target != null)
                {
                    var dir = (target - eye).Normalize();
                    var upRef = Math.Abs(dir.DotProduct(XYZ.BasisZ)) > 0.99 ? XYZ.BasisY : XYZ.BasisZ;
                    var right = dir.CrossProduct(upRef).Normalize();
                    var up = right.CrossProduct(dir).Normalize();
                    v3d.SetOrientation(new ViewOrientation3D(eye, up, dir));
                }

                _doc.Regenerate();

                var opt = new ImageExportOptions
                {
                    FilePath = outputPrefix,
                    ExportRange = ExportRange.SetOfViews,
                    ZoomType = ZoomFitType.FitToPage,
                    PixelSize = pixelSize,
                    HLRandWFViewsFileType = ImageFileType.PNG,
                    ShadowViewsFileType = ImageFileType.PNG,
                    ImageResolution = ImageResolution.DPI_150
                };
                opt.SetViewsAndSheets(new List<ElementId> { v3d.Id });
                _doc.ExportImage(opt);

                tx.RollBack();
            }

            if (string.IsNullOrEmpty(outDir)) outDir = ".";
            return Directory.GetFiles(outDir, baseName + "*.png")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }

        /// <summary>
        /// Parses an AutoCAD DWG directly in-memory using ACadSharp (no Revit CAD import).
        /// </summary>
        public SepParsedDwg ParseDwg(string dwgPath) => SepDwgParser.Parse(dwgPath);

        /// <summary>
        /// Live .NET reflection lookup against the loaded RevitAPI.dll of this Revit release.
        /// </summary>
        public SepApiLookupResult InspectApi(string query, int maxResults = 25)
            => SepApiLookupService.Lookup(_uiapp.Application.VersionNumber, query, maxResults);
    }
}
