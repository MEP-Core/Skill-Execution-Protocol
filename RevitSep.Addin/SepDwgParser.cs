using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;

using CadLine = ACadSharp.Entities.Line;

namespace RevitSep.Addin
{
    public class SepParsedDwg
    {
        public List<SepCadSegment> Segments { get; set; } = new List<SepCadSegment>();
        public List<SepCadText> Texts { get; set; } = new List<SepCadText>();
    }

    public class SepCadSegment
    {
        public string Id { get; set; }
        public string Layer { get; set; }
        public double X1 { get; set; }
        public double Y1 { get; set; }
        public double X2 { get; set; }
        public double Y2 { get; set; }
    }

    public class SepCadText
    {
        public string Id { get; set; }
        public string Layer { get; set; }
        public string Text { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
    }

    /// <summary>
    /// In-memory AutoCAD DWG parser via ACadSharp (no Revit CAD import required).
    /// Adapted from RevitGeminiBimPlugin's DwgParserService for SEP multi-target (net48 + net8).
    /// </summary>
    public static class SepDwgParser
    {
        private static readonly string[] IgnoredKeywords =
        {
            "подложка", "планиров", "штрих", "hatch", "ramka", "рамка"
        };

        public static SepParsedDwg Parse(string filePath)
        {
            var result = new SepParsedDwg();
            int segCounter = 1;
            int txtCounter = 1;

            CadDocument cadDoc = DwgReader.Read(filePath);
            foreach (Entity entity in cadDoc.Entities)
            {
                ProcessEntity(entity, 0, 0, ref segCounter, ref txtCounter, result, 0);
            }
            return result;
        }

        private static void ProcessEntity(Entity entity, double offsetX, double offsetY, ref int segCounter, ref int txtCounter, SepParsedDwg result, int depth)
        {
            if (depth > 2) return;
            string layerName = entity.Layer?.Name ?? "0";
            if (IsIgnoredName(layerName)) return;

            if (entity is CadLine line)
            {
                double x1 = line.StartPoint.X + offsetX;
                double y1 = line.StartPoint.Y + offsetY;
                double x2 = line.EndPoint.X + offsetX;
                double y2 = line.EndPoint.Y + offsetY;
                if (Math.Sqrt(Math.Pow(x2 - x1, 2) + Math.Pow(y2 - y1, 2)) < 5.0) return;

                result.Segments.Add(new SepCadSegment
                {
                    Id = $"L{segCounter++}",
                    Layer = layerName,
                    X1 = Math.Round(x1, 1),
                    Y1 = Math.Round(y1, 1),
                    X2 = Math.Round(x2, 1),
                    Y2 = Math.Round(y2, 1)
                });
            }
            else if (entity is LwPolyline poly && poly.Vertices.Count >= 2)
            {
                for (int i = 0; i < poly.Vertices.Count - 1; i++)
                {
                    var v1 = poly.Vertices[i].Location;
                    var v2 = poly.Vertices[i + 1].Location;
                    double x1 = v1.X + offsetX, y1 = v1.Y + offsetY;
                    double x2 = v2.X + offsetX, y2 = v2.Y + offsetY;
                    if (Math.Sqrt(Math.Pow(x2 - x1, 2) + Math.Pow(y2 - y1, 2)) < 5.0) continue;

                    result.Segments.Add(new SepCadSegment
                    {
                        Id = $"L{segCounter++}",
                        Layer = layerName,
                        X1 = Math.Round(x1, 1),
                        Y1 = Math.Round(y1, 1),
                        X2 = Math.Round(x2, 1),
                        Y2 = Math.Round(y2, 1)
                    });
                }
            }
            else if (entity is TextEntity dbText)
            {
                string clean = CleanText(dbText.Value);
                if (!string.IsNullOrWhiteSpace(clean))
                {
                    result.Texts.Add(new SepCadText
                    {
                        Id = $"T{txtCounter++}",
                        Layer = layerName,
                        Text = clean,
                        X = Math.Round(dbText.InsertPoint.X + offsetX, 1),
                        Y = Math.Round(dbText.InsertPoint.Y + offsetY, 1)
                    });
                }
            }
            else if (entity is MText mText)
            {
                string clean = CleanText(mText.Value);
                if (!string.IsNullOrWhiteSpace(clean))
                {
                    result.Texts.Add(new SepCadText
                    {
                        Id = $"T{txtCounter++}",
                        Layer = layerName,
                        Text = clean,
                        X = Math.Round(mText.InsertPoint.X + offsetX, 1),
                        Y = Math.Round(mText.InsertPoint.Y + offsetY, 1)
                    });
                }
            }
            else if (entity is MultiLeader mLeader)
            {
                if (TryExtractMultiLeaderText(mLeader, out string raw, out double lx, out double ly))
                {
                    string clean = CleanText(raw);
                    if (!string.IsNullOrWhiteSpace(clean))
                    {
                        result.Texts.Add(new SepCadText
                        {
                            Id = $"T{txtCounter++}",
                            Layer = layerName,
                            Text = clean,
                            X = Math.Round(lx + offsetX, 1),
                            Y = Math.Round(ly + offsetY, 1)
                        });
                    }
                }
            }
            else if (entity is Insert insert)
            {
                string blockName = insert.Block?.Name ?? "";
                if (IsIgnoredName(blockName)) return;

                if (insert.Attributes != null)
                {
                    foreach (AttributeEntity attr in insert.Attributes)
                    {
                        string clean = CleanText(attr.Value);
                        if (!string.IsNullOrWhiteSpace(clean))
                        {
                            result.Texts.Add(new SepCadText
                            {
                                Id = $"T{txtCounter++}",
                                Layer = layerName,
                                Text = clean,
                                X = Math.Round(attr.InsertPoint.X + offsetX, 1),
                                Y = Math.Round(attr.InsertPoint.Y + offsetY, 1)
                            });
                        }
                    }
                }

                if (insert.Block != null && Math.Abs(insert.Rotation) < 0.01 && Math.Abs(insert.XScale - 1.0) < 0.01)
                {
                    foreach (Entity child in insert.Block.Entities)
                    {
                        ProcessEntity(child, offsetX + insert.InsertPoint.X, offsetY + insert.InsertPoint.Y, ref segCounter, ref txtCounter, result, depth + 1);
                    }
                }
            }
        }

        private static bool TryExtractMultiLeaderText(MultiLeader mLeader, out string text, out double x, out double y)
        {
            text = null; x = 0; y = 0;
            object ctx = mLeader.ContextData;
            if (ctx == null) return false;

            Type ctxType = ctx.GetType();
            PropertyInfo textProp = ctxType.GetProperty("TextLabel") ?? ctxType.GetProperty("TextString");
            if (textProp != null) text = textProp.GetValue(ctx) as string;

            PropertyInfo locProp = ctxType.GetProperty("TextLocation") ?? ctxType.GetProperty("BasePoint");
            if (locProp != null)
            {
                object ptObj = locProp.GetValue(ctx);
                if (ptObj != null)
                {
                    Type ptType = ptObj.GetType();
                    x = Convert.ToDouble(ptType.GetProperty("X")?.GetValue(ptObj) ?? 0.0);
                    y = Convert.ToDouble(ptType.GetProperty("Y")?.GetValue(ptObj) ?? 0.0);
                }
            }
            return !string.IsNullOrWhiteSpace(text);
        }

        private static string CleanText(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Replace(@"\P", " / ").Replace(@"\p", " / ");
            s = Regex.Replace(s, @"\\[A-Za-z0-9]+;", "");
            s = Regex.Replace(s, @"\{\\[^;]+;", "");
            return s.Replace("{", "").Replace("}", "").Replace("%%p", "±").Replace("%%c", "Ø").Trim();
        }

        private static bool IsIgnoredName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string lower = name.ToLowerInvariant();
            return IgnoredKeywords.Any(k => lower.Contains(k));
        }
    }
}
