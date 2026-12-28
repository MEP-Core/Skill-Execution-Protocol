using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitSep.Protocol;

namespace RevitSep.Addin
{
    /// <summary>
    /// Fast in-process reflection lookup against the exact loaded RevitAPI.dll & RevitAPIUI.dll.
    /// Supports queries like "FamilyItemFactory.NewBlend", "Pipe.Create", "BuiltInParameter.EXTRUSION", "Blend".
    /// </summary>
    public static class SepApiLookupService
    {
        public static SepApiLookupResult Lookup(string revitVersion, string query, int maxResults = 30)
        {
            var result = new SepApiLookupResult
            {
                RevitVersion = revitVersion,
                Query = query ?? ""
            };

            if (string.IsNullOrWhiteSpace(query)) return result;
            if (maxResults <= 0) maxResults = 30;
            if (maxResults > 100) maxResults = 100;

            var assemblies = new[] { typeof(Document).Assembly, typeof(UIApplication).Assembly };
            string q = query.Trim();
            string typePart = null;
            string memberPart = null;

            int dotIdx = q.LastIndexOf('.');
            if (dotIdx > 0 && dotIdx < q.Length - 1)
            {
                typePart = q.Substring(0, dotIdx);
                memberPart = q.Substring(dotIdx + 1);
            }

            foreach (var asm in assemblies)
            {
                Type[] types;
                try { types = asm.GetExportedTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }

                foreach (var t in types)
                {
                    if (result.Matches.Count >= maxResults)
                    {
                        result.Truncated = true;
                        return result;
                    }

                    if (typePart != null)
                    {
                        bool typeMatches = string.Equals(t.Name, typePart, StringComparison.OrdinalIgnoreCase)
                                        || string.Equals(t.FullName, typePart, StringComparison.OrdinalIgnoreCase)
                                        || (t.FullName != null && t.FullName.EndsWith("." + typePart, StringComparison.OrdinalIgnoreCase));
                        if (!typeMatches) continue;

                        if (t.IsEnum)
                        {
                            foreach (var valName in Enum.GetNames(t))
                            {
                                if (valName.IndexOf(memberPart, StringComparison.OrdinalIgnoreCase) < 0) continue;
                                result.Matches.Add(new SepApiMemberInfo
                                {
                                    TypeName = t.FullName,
                                    MemberName = valName,
                                    Kind = "enum",
                                    Signature = $"{t.Name}.{valName}"
                                });
                                if (result.Matches.Count >= maxResults) { result.Truncated = true; return result; }
                            }
                            continue;
                        }

                        var flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                        foreach (var m in t.GetMethods(flags))
                        {
                            if (m.IsSpecialName) continue;
                            if (m.Name.IndexOf(memberPart, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            result.Matches.Add(new SepApiMemberInfo
                            {
                                TypeName = t.FullName,
                                MemberName = m.Name,
                                Kind = "method",
                                Signature = FormatMethod(m)
                            });
                            if (result.Matches.Count >= maxResults) { result.Truncated = true; return result; }
                        }

                        foreach (var p in t.GetProperties(flags))
                        {
                            if (p.Name.IndexOf(memberPart, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            string acc = (p.CanRead ? "get; " : "") + (p.CanWrite ? "set; " : "");
                            result.Matches.Add(new SepApiMemberInfo
                            {
                                TypeName = t.FullName,
                                MemberName = p.Name,
                                Kind = "property",
                                Signature = $"{FormatType(p.PropertyType)} {p.Name} {{ {acc}}}"
                            });
                            if (result.Matches.Count >= maxResults) { result.Truncated = true; return result; }
                        }
                    }
                    else
                    {
                        if (t.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        result.Matches.Add(new SepApiMemberInfo
                        {
                            TypeName = t.FullName,
                            MemberName = t.Name,
                            Kind = t.IsEnum ? "enum" : (t.IsInterface ? "interface" : "type"),
                            Signature = t.FullName
                        });
                    }
                }
            }

            return result;
        }

        private static string FormatMethod(MethodInfo m)
        {
            string mod = m.IsStatic ? "static " : "";
            string ps = string.Join(", ", m.GetParameters().Select(p => $"{FormatType(p.ParameterType)} {p.Name}"));
            return $"{mod}{FormatType(m.ReturnType)} {m.Name}({ps})";
        }

        private static string FormatType(Type t)
        {
            if (t == typeof(void)) return "void";
            if (t == typeof(string)) return "string";
            if (t == typeof(int)) return "int";
            if (t == typeof(double)) return "double";
            if (t == typeof(bool)) return "bool";
            if (t.IsGenericType)
            {
                string baseName = t.Name.Split('`')[0];
                string args = string.Join(", ", t.GetGenericArguments().Select(FormatType));
                return $"{baseName}<{args}>";
            }
            return t.Name;
        }
    }
}
