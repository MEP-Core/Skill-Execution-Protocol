using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using RevitSep.Protocol;

namespace RevitSep.Addin
{
    public static class SepRoslynEngine
    {
        private static ScriptOptions _cachedOptions;
        private static readonly object OptionsLock = new object();

        /// <summary>
        /// Pre-warms Roslyn metadata references and JIT compiler in background on Revit startup
        /// so the very first user script executes in ~300ms instead of ~2s.
        /// </summary>
        public static void WarmupInBackground()
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var opts = GetScriptOptions();
                    var s = CSharpScript.Create<object>("return 0;", opts, typeof(SepGlobals));
                    s.Compile();
                }
                catch { }
            });
        }

        private static ScriptOptions GetScriptOptions()
        {
            if (_cachedOptions != null) return _cachedOptions;
            lock (OptionsLock)
            {
                if (_cachedOptions != null) return _cachedOptions;

            var assemblies = new List<Assembly>
            {
                typeof(object).Assembly,
                typeof(Enumerable).Assembly,
                typeof(List<>).Assembly,
                typeof(System.Text.RegularExpressions.Regex).Assembly,
                typeof(Document).Assembly,       // RevitAPI.dll
                typeof(UIApplication).Assembly,  // RevitAPIUI.dll
                typeof(SepGlobals).Assembly,     // RevitSep.Addin.dll
                typeof(SepConstants).Assembly,   // RevitSep.Protocol.dll
                typeof(Newtonsoft.Json.JsonConvert).Assembly,
                typeof(ACadSharp.CadDocument).Assembly
            };

            // Add netstandard / System.Runtime if loaded
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.IsDynamic || string.IsNullOrEmpty(asm.Location)) continue;
                string name = asm.GetName().Name;
                if (name == "netstandard" || name == "System.Runtime" || name == "System.Core" || name == "System.Collections")
                {
                    if (!assemblies.Contains(asm)) assemblies.Add(asm);
                }
            }

            var refs = assemblies
                .Where(a => a != null && !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
                .Distinct()
                .Select(a => MetadataReference.CreateFromFile(a.Location))
                .ToList();

            _cachedOptions = ScriptOptions.Default
                .AddReferences(refs)
                .AddImports(
                    "System",
                    "System.IO",
                    "System.Linq",
                    "System.Text",
                    "System.Text.RegularExpressions",
                    "System.Collections.Generic",
                    "Autodesk.Revit.DB",
                    "Autodesk.Revit.DB.Plumbing",
                    "Autodesk.Revit.DB.Mechanical",
                    "Autodesk.Revit.DB.Electrical",
                    "Autodesk.Revit.DB.Architecture",
                    "Autodesk.Revit.DB.Structure",
                    "Autodesk.Revit.DB.Lighting",
                    "Autodesk.Revit.UI",
                    "Newtonsoft.Json",
                    "RevitSep.Addin",
                    "RevitSep.Protocol"
                );

                return _cachedOptions;
            }
        }

        public static SepExecResult Execute(UIApplication uiapp, SepExecRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Code))
                throw new ArgumentException("SEP exec request requires non-empty C# 'code'.");

            Document targetDoc = ResolveTargetDocument(uiapp, req.DocumentTitle);
            var helpers = new SepHelpers(uiapp, targetDoc);
            var globals = new SepGlobals
            {
                UiApp = uiapp,
                App = uiapp.Application,
                UiDoc = uiapp.ActiveUIDocument,
                Doc = targetDoc,
                Sep = helpers
            };

            var failures = new List<SepFailureItem>();
            EventHandler<FailuresProcessingEventArgs> failHandler = (s, e) =>
            {
                try
                {
                    var fa = e.GetFailuresAccessor();
                    bool hasWarnings = false;
                    foreach (var fm in fa.GetFailureMessages())
                    {
                        var sev = fm.GetSeverity();
                        if (sev == FailureSeverity.Warning) hasWarnings = true;
                        failures.Add(new SepFailureItem
                        {
                            Severity = sev.ToString(),
                            Description = fm.GetDescriptionText(),
                            ElementCount = fm.GetFailingElementIds()?.Count ?? 0
                        });
                    }
                    if (hasWarnings)
                    {
                        fa.DeleteAllWarnings();
                    }
                }
                catch { }
            };

            var consoleBuf = new StringBuilder();
            TextWriter origOut = Console.Out;
            var captureWriter = new StringWriter(consoleBuf);

            TransactionGroup dryRunGroup = null;
            uiapp.Application.FailuresProcessing += failHandler;
            Console.SetOut(captureWriter);

            try
            {
                if (req.DryRun && targetDoc != null && !targetDoc.IsReadOnly)
                {
                    dryRunGroup = new TransactionGroup(targetDoc, "SEP DryRun Sandbox");
                    dryRunGroup.Start();
                }

                var script = CSharpScript.Create<object>(req.Code, GetScriptOptions(), typeof(SepGlobals));
                var diagnostics = script.Compile();
                var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
                if (errors.Count > 0)
                {
                    string msg = string.Join("\n", errors.Select(d => d.ToString()));
                    throw new InvalidOperationException("Compilation failed:\n" + msg);
                }

                var state = script.RunAsync(globals).GetAwaiter().GetResult();

                if (dryRunGroup != null && dryRunGroup.HasStarted())
                {
                    dryRunGroup.RollBack();
                }

                string retStr = null;
                if (state.ReturnValue != null)
                {
                    retStr = state.ReturnValue is string sVal
                        ? sVal
                        : Newtonsoft.Json.JsonConvert.SerializeObject(state.ReturnValue, Newtonsoft.Json.Formatting.Indented);
                }

                return new SepExecResult
                {
                    ReturnValue = retStr,
                    Logs = helpers.Logs,
                    ConsoleOutput = consoleBuf.ToString(),
                    DryRun = req.DryRun,
                    Failures = failures,
                    DocumentTitle = targetDoc?.Title
                };
            }
            catch
            {
                try
                {
                    if (dryRunGroup != null && dryRunGroup.HasStarted())
                        dryRunGroup.RollBack();
                }
                catch { }
                throw;
            }
            finally
            {
                Console.SetOut(origOut);
                uiapp.Application.FailuresProcessing -= failHandler;
                dryRunGroup?.Dispose();
            }
        }

        private static Document ResolveTargetDocument(UIApplication uiapp, string docTitle)
        {
            if (string.IsNullOrWhiteSpace(docTitle))
                return uiapp.ActiveUIDocument?.Document;

            foreach (Document d in uiapp.Application.Documents)
            {
                if (string.Equals(d.Title, docTitle, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetFileNameWithoutExtension(d.Title), docTitle, StringComparison.OrdinalIgnoreCase))
                {
                    return d;
                }
            }
            throw new InvalidOperationException($"Document '{docTitle}' is not open in Revit.");
        }
    }
}
