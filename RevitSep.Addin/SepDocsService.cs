using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitSep.Protocol;

namespace RevitSep.Addin
{
    public static class SepDocsService
    {
        public static object Handle(UIApplication uiapp, SepDocRequest req)
        {
            string action = (req.Action ?? "list").Trim().ToLowerInvariant();
            var app = uiapp.Application;

            switch (action)
            {
                case "list":
                    return ListDocs(uiapp);

                case "open":
                {
                    if (string.IsNullOrWhiteSpace(req.FilePath) || !File.Exists(req.FilePath))
                        throw new FileNotFoundException($"File not found: '{req.FilePath}'");

                    if (req.Activate)
                    {
                        var uidoc = uiapp.OpenAndActivateDocument(req.FilePath);
                        return ToInfo(uidoc.Document, true);
                    }
                    else
                    {
                        var doc = app.OpenDocumentFile(req.FilePath);
                        return ToInfo(doc, false);
                    }
                }

                case "new_project":
                {
                    string tpl = req.TemplatePath;
                    if (string.IsNullOrWhiteSpace(tpl))
                    {
                        tpl = FindDefaultProjectTemplate(app);
                    }
                    Document doc = !string.IsNullOrWhiteSpace(tpl) && File.Exists(tpl)
                        ? app.NewProjectDocument(tpl)
                        : app.NewProjectDocument(UnitSystem.Metric);

                    string savePath = req.FilePath;
                    if (string.IsNullOrWhiteSpace(savePath))
                    {
                        string scratchDir = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "RevitSEP", "scratch");
                        Directory.CreateDirectory(scratchDir);
                        savePath = Path.Combine(scratchDir, $"sep_project_R{app.VersionNumber}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.rvt");
                    }

                    doc.SaveAs(savePath, new SaveAsOptions { OverwriteExistingFile = true });
                    if (req.Activate)
                    {
                        doc.Close(false);
                        var uidoc = uiapp.OpenAndActivateDocument(savePath);
                        return ToInfo(uidoc.Document, true);
                    }
                    return ToInfo(doc, false);
                }

                case "new_family":
                {
                    string tpl = req.TemplatePath;
                    if (string.IsNullOrWhiteSpace(tpl))
                    {
                        tpl = FindDefaultFamilyTemplate(app);
                    }
                    if (string.IsNullOrWhiteSpace(tpl) || !File.Exists(tpl))
                        throw new FileNotFoundException($"Family template (.rft) not found. Specify templatePath.");

                    var doc = app.NewFamilyDocument(tpl);
                    string savePath = req.FilePath;
                    if (string.IsNullOrWhiteSpace(savePath))
                    {
                        string scratchDir = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "RevitSEP", "scratch");
                        Directory.CreateDirectory(scratchDir);
                        savePath = Path.Combine(scratchDir, $"sep_family_R{app.VersionNumber}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.rfa");
                    }
                    doc.SaveAs(savePath, new SaveAsOptions { OverwriteExistingFile = true });
                    if (req.Activate)
                    {
                        doc.Close(false);
                        var uidoc = uiapp.OpenAndActivateDocument(savePath);
                        return ToInfo(uidoc.Document, true);
                    }
                    return ToInfo(doc, false);
                }

                case "save":
                {
                    var doc = ResolveDoc(uiapp, req.DocumentTitle);
                    doc.Save();
                    return ToInfo(doc, uiapp.ActiveUIDocument?.Document?.Equals(doc) == true);
                }

                case "save_as":
                {
                    if (string.IsNullOrWhiteSpace(req.FilePath))
                        throw new ArgumentException("filePath is required for save_as.");
                    var doc = ResolveDoc(uiapp, req.DocumentTitle);
                    doc.SaveAs(req.FilePath, new SaveAsOptions { OverwriteExistingFile = true });
                    return ToInfo(doc, uiapp.ActiveUIDocument?.Document?.Equals(doc) == true);
                }

                case "close":
                {
                    var doc = ResolveDoc(uiapp, req.DocumentTitle);
                    string title = doc.Title;
                    bool closed = doc.Close(req.Save);
                    return new { closed, title };
                }

                default:
                    throw new ArgumentException($"Unsupported docs action '{req.Action}'.");
            }
        }

        private static List<SepDocInfo> ListDocs(UIApplication uiapp)
        {
            var list = new List<SepDocInfo>();
            var active = uiapp.ActiveUIDocument?.Document;
            foreach (Document d in uiapp.Application.Documents)
            {
                if (d.IsLinked) continue;
                list.Add(ToInfo(d, active != null && d.Equals(active)));
            }
            return list;
        }

        private static Document ResolveDoc(UIApplication uiapp, string title)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                var active = uiapp.ActiveUIDocument?.Document;
                if (active == null) throw new InvalidOperationException("No active document.");
                return active;
            }
            foreach (Document d in uiapp.Application.Documents)
            {
                if (string.Equals(d.Title, title, StringComparison.OrdinalIgnoreCase))
                    return d;
            }
            throw new InvalidOperationException($"Document '{title}' not found.");
        }

        private static SepDocInfo ToInfo(Document d, bool isActive)
        {
            return new SepDocInfo
            {
                Title = d.Title,
                PathName = d.PathName,
                IsActive = isActive,
                IsFamilyDocument = d.IsFamilyDocument,
                IsModified = d.IsModified,
                IsWorkshared = d.IsWorkshared
            };
        }

        private static string FindDefaultProjectTemplate(Autodesk.Revit.ApplicationServices.Application app)
        {
            string tpl = app.DefaultProjectTemplate;
            if (!string.IsNullOrWhiteSpace(tpl) && File.Exists(tpl)) return tpl;
            return null;
        }

        private static string FindDefaultFamilyTemplate(Autodesk.Revit.ApplicationServices.Application app)
        {
            string root = app.FamilyTemplatePath;
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;
            var all = Directory.GetFiles(root, "*.rft", SearchOption.AllDirectories);
            return all.FirstOrDefault(f => f.IndexOf("типовая модель", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? all.FirstOrDefault(f => f.IndexOf("Generic Model", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? all.FirstOrDefault();
        }
    }
}
