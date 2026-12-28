using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.UI;
using Newtonsoft.Json;
using RevitSep.Protocol;

namespace RevitSep.Addin
{
    public class SepWorkItem
    {
        public SepRequest Request { get; set; }
        public TaskCompletionSource<SepResponse> Completion { get; } = new TaskCompletionSource<SepResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public class SepExternalEventHandler : IExternalEventHandler
    {
        private readonly ConcurrentQueue<SepWorkItem> _queue = new ConcurrentQueue<SepWorkItem>();
        private readonly Action<string> _setUiState;

        public SepExternalEventHandler(Action<string> setUiState)
        {
            _setUiState = setUiState;
        }

        public Task<SepResponse> EnqueueAsync(SepRequest request, ExternalEvent extEvent)
        {
            var item = new SepWorkItem { Request = request };
            _queue.Enqueue(item);
            extEvent.Raise();
            return item.Completion.Task;
        }

        public void Execute(UIApplication uiapp)
        {
            while (_queue.TryDequeue(out var item))
            {
                var sw = Stopwatch.StartNew();
                _setUiState?.Invoke("Busy");
                SepActivityEntry activity = null;

                try
                {
                    string method = (item.Request.Method ?? "").Trim().ToLowerInvariant();
                    activity = CreateActivityEntry(method, item.Request);

                    var resp = DispatchOnUiThread(uiapp, item.Request, sw, activity);
                    item.Completion.TrySetResult(resp);
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    if (activity != null)
                    {
                        SepActivityBus.CompleteAction(activity, SepActivityState.Error, sw.ElapsedMilliseconds, SepActivityBus.FormatHumanError(ex.Message));
                    }
                    item.Completion.TrySetResult(SepResponse.Fail(
                        item.Request.Id,
                        "INTERNAL_ERROR",
                        $"{ex.GetType().Name}: {ex.Message}",
                        sw.ElapsedMilliseconds));
                }
                finally
                {
                    _setUiState?.Invoke("Ready");
                }
            }
        }

        private SepActivityEntry CreateActivityEntry(string method, SepRequest req)
        {
            if (method == "exec")
            {
                var execReq = req.Params?.ToObject<SepExecRequest>() ?? new SepExecRequest();
                string title = SepActivityBus.InferExecTitle(execReq.Summary, execReq.Code, execReq.DryRun);
                string initDetail = execReq.DryRun ? "Режим проверки (изменения будут отменены)" : null;
                return SepActivityBus.BeginAction(title, initDetail);
            }
            if (method == "docs")
            {
                var docReq = req.Params?.ToObject<SepDocRequest>() ?? new SepDocRequest();
                return SepActivityBus.BeginAction(SepActivityBus.FormatDocsTitle(docReq.Action, docReq.FilePath, docReq.DocumentTitle));
            }
            return null;
        }

        private SepResponse DispatchOnUiThread(UIApplication uiapp, SepRequest req, Stopwatch sw, SepActivityEntry activity)
        {
            string method = (req.Method ?? "").Trim().ToLowerInvariant();
            switch (method)
            {
                case "ping":
                    sw.Stop();
                    return SepResponse.Ok(req.Id, SepApplication.Instance?.GetCurrentInfo(), sw.ElapsedMilliseconds);

                case "exec":
                {
                    var execReq = req.Params?.ToObject<SepExecRequest>() ?? new SepExecRequest();
                    var res = SepRoslynEngine.Execute(uiapp, execReq);
                    Interlocked.Increment(ref SepApplication.ExecutedScriptsCount);
                    sw.Stop();
                    res.ExecutionTimeMs = sw.ElapsedMilliseconds;

                    // Build clean human-readable details (no raw code / JSON dumps)
                    string details = BuildHumanExecDetails(res);
                    var state = execReq.DryRun ? SepActivityState.DryRun : SepActivityState.Success;
                    SepActivityBus.CompleteAction(activity, state, sw.ElapsedMilliseconds, details);
                    SepApplication.Instance?.PushBusStatus();

                    return SepResponse.Ok(req.Id, res, sw.ElapsedMilliseconds);
                }

                case "docs":
                {
                    var docReq = req.Params?.ToObject<SepDocRequest>() ?? new SepDocRequest();
                    var res = SepDocsService.Handle(uiapp, docReq);
                    Interlocked.Increment(ref SepApplication.ExecutedScriptsCount);
                    sw.Stop();

                    string details = BuildHumanDocsDetails(docReq, res);
                    SepActivityBus.CompleteAction(activity, SepActivityState.Success, sw.ElapsedMilliseconds, details);
                    SepApplication.Instance?.PushBusStatus();

                    return SepResponse.Ok(req.Id, res, sw.ElapsedMilliseconds);
                }

                case "api_lookup":
                {
                    var apiReq = req.Params?.ToObject<SepApiLookupRequest>() ?? new SepApiLookupRequest();
                    var res = SepApiLookupService.Lookup(uiapp.Application.VersionNumber, apiReq.Query, apiReq.MaxResults);
                    sw.Stop();
                    return SepResponse.Ok(req.Id, res, sw.ElapsedMilliseconds);
                }

                default:
                    sw.Stop();
                    return SepResponse.Fail(req.Id, "UNKNOWN_METHOD", $"Unsupported SEP method '{req.Method}'. Supported: ping, exec, docs, api_lookup.", sw.ElapsedMilliseconds);
            }
        }

        private static string BuildHumanExecDetails(SepExecResult res)
        {
            var parts = new List<string>();
            if (res.Logs != null && res.Logs.Count > 0)
            {
                // Show up to 2 concise user-facing log lines
                foreach (var line in res.Logs.Take(2))
                {
                    string clean = line.Trim();
                    if (clean.Length > 120) clean = clean.Substring(0, 117) + "...";
                    if (!string.IsNullOrEmpty(clean)) parts.Add(clean);
                }
            }

            if (res.Failures != null && res.Failures.Count > 0)
            {
                int warns = res.Failures.Count(f => string.Equals(f.Severity, "Warning", StringComparison.OrdinalIgnoreCase));
                int errs = res.Failures.Count - warns;
                if (errs > 0) parts.Add($"Ошибок Revit: {errs}");
                if (warns > 0) parts.Add($"Предупреждений Revit: {warns}");
            }

            if (parts.Count == 0)
            {
                return res.DryRun
                    ? "Проверка прошла успешно, модель не изменена."
                    : "Операция выполнена без предупреждений.";
            }

            return string.Join("\n", parts);
        }

        private static string BuildHumanDocsDetails(SepDocRequest req, object res)
        {
            if (res is List<SepDocInfo> list)
                return $"Открыто документов: {list.Count}";
            if (res is SepDocInfo info && !string.IsNullOrWhiteSpace(info.Title))
                return $"{(info.IsFamilyDocument ? "Семейство" : "Проект")}: «{info.Title}»";
            return null;
        }

        public string GetName() => "SEP (Skill-Execution Protocol) ExternalEvent Handler";
    }

    public class SepPipeServer
    {
        private readonly string _pipeName;
        private readonly SepExternalEventHandler _handler;
        private readonly ExternalEvent _externalEvent;
        private CancellationTokenSource _cts;
        private Task _listenTask;

        public SepPipeServer(string pipeName, SepExternalEventHandler handler, ExternalEvent externalEvent)
        {
            _pipeName = pipeName;
            _handler = handler;
            _externalEvent = externalEvent;
        }

        public void Start()
        {
            _cts = new CancellationTokenSource();
            _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token));
        }

        public void Stop()
        {
            try { _cts?.Cancel(); } catch { }
        }

        private async Task ListenLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                NamedPipeServerStream server = null;
                try
                {
                    server = new NamedPipeServerStream(
                        _pipeName,
                        PipeDirection.InOut,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    var connectedPipe = server;
                    server = null;
                    _ = Task.Run(() => HandleClientAsync(connectedPipe, ct), ct);
                }
                catch (OperationCanceledException)
                {
                    server?.Dispose();
                    break;
                }
                catch
                {
                    server?.Dispose();
                    await Task.Delay(250, ct).ConfigureAwait(false);
                }
            }
        }

        private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
        {
            using (pipe)
            {
                try
                {
                    string reqJson = await SepTransport.ReadMessageAsync(pipe, ct).ConfigureAwait(false);
                    if (string.IsNullOrEmpty(reqJson)) return;

                    SepRequest req;
                    try
                    {
                        req = JsonConvert.DeserializeObject<SepRequest>(reqJson);
                    }
                    catch (Exception ex)
                    {
                        var bad = SepResponse.Fail("", "BAD_JSON", ex.Message);
                        await SepTransport.WriteMessageAsync(pipe, JsonConvert.SerializeObject(bad), ct).ConfigureAwait(false);
                        return;
                    }

                    SepResponse resp;
                    string method = (req?.Method ?? "").Trim().ToLowerInvariant();
                    if (method == "ping")
                    {
                        resp = SepResponse.Ok(req.Id, SepApplication.Instance?.GetCurrentInfo());
                    }
                    else if (method == "api_lookup")
                    {
                        var sw = Stopwatch.StartNew();
                        var apiReq = req.Params?.ToObject<SepApiLookupRequest>() ?? new SepApiLookupRequest();
                        string ver = SepApplication.Instance?.GetCurrentInfo()?.RevitVersion ?? "";
                        var entry = SepActivityBus.BeginAction($"Справка по Revit API: {apiReq.Query}");
                        var res = SepApiLookupService.Lookup(ver, apiReq.Query, apiReq.MaxResults);
                        sw.Stop();
                        SepActivityBus.CompleteAction(entry, SepActivityState.Success, sw.ElapsedMilliseconds, $"Найдено совпадений: {res.Matches.Count}");
                        resp = SepResponse.Ok(req.Id, res, sw.ElapsedMilliseconds);
                    }
                    else
                    {
                        resp = await _handler.EnqueueAsync(req, _externalEvent).ConfigureAwait(false);
                    }

                    string respJson = JsonConvert.SerializeObject(resp);
                    await SepTransport.WriteMessageAsync(pipe, respJson, ct).ConfigureAwait(false);
                }
                catch { }
            }
        }
    }
}
