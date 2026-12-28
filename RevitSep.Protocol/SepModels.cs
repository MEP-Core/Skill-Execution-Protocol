using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RevitSep.Protocol
{
    public static class SepConstants
    {
        public const string ProtocolName = "SEP";
        public const string ProtocolVersion = "1.0.0";
        public const string PipePrefix = "RevitSEP-";

        public static string GetRegistryDirectory()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return System.IO.Path.Combine(localAppData, "RevitSEP", "instances");
        }

        public static string GetPipeName(string revitVersion, int pid)
        {
            return $"{PipePrefix}{revitVersion}-{pid}";
        }
    }

    public class SepInstanceInfo
    {
        [JsonProperty("protocol")] public string Protocol { get; set; } = SepConstants.ProtocolName;
        [JsonProperty("protocolVersion")] public string ProtocolVersion { get; set; } = SepConstants.ProtocolVersion;
        [JsonProperty("processId")] public int ProcessId { get; set; }
        [JsonProperty("revitVersion")] public string RevitVersion { get; set; }
        [JsonProperty("revitBuild")] public string RevitBuild { get; set; }
        [JsonProperty("pipeName")] public string PipeName { get; set; }
        [JsonProperty("activeDocumentTitle")] public string ActiveDocumentTitle { get; set; }
        [JsonProperty("activeDocumentPath")] public string ActiveDocumentPath { get; set; }
        [JsonProperty("isFamilyDocument")] public bool IsFamilyDocument { get; set; }
        [JsonProperty("isDocumentOpen")] public bool IsDocumentOpen { get; set; }
        [JsonProperty("uiState")] public string UiState { get; set; } = "Ready";
        [JsonProperty("startTimeUtc")] public DateTime StartTimeUtc { get; set; }
        [JsonProperty("lastHeartbeatUtc")] public DateTime LastHeartbeatUtc { get; set; }
    }

    public class SepRequest
    {
        [JsonProperty("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N");
        [JsonProperty("method")] public string Method { get; set; }
        [JsonProperty("params")] public JObject Params { get; set; } = new JObject();
    }

    public class SepResponse
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("success")] public bool Success { get; set; }
        [JsonProperty("result")] public JToken Result { get; set; }
        [JsonProperty("error")] public SepError Error { get; set; }
        [JsonProperty("elapsedMs")] public long ElapsedMs { get; set; }

        public static SepResponse Ok(string id, object result, long elapsedMs = 0)
        {
            return new SepResponse
            {
                Id = id,
                Success = true,
                Result = result != null ? JToken.FromObject(result) : null,
                ElapsedMs = elapsedMs
            };
        }

        public static SepResponse Fail(string id, string code, string message, long elapsedMs = 0)
        {
            return new SepResponse
            {
                Id = id,
                Success = false,
                Error = new SepError { Code = code, Message = message },
                ElapsedMs = elapsedMs
            };
        }
    }

    public class SepError
    {
        [JsonProperty("code")] public string Code { get; set; }
        [JsonProperty("message")] public string Message { get; set; }
    }

    public class SepExecRequest
    {
        [JsonProperty("code")] public string Code { get; set; }
        [JsonProperty("summary")] public string Summary { get; set; }
        [JsonProperty("dryRun")] public bool DryRun { get; set; }
        [JsonProperty("documentTitle")] public string DocumentTitle { get; set; }
        [JsonProperty("timeoutSeconds")] public int TimeoutSeconds { get; set; } = 120;
    }

    public class SepFailureItem
    {
        [JsonProperty("severity")] public string Severity { get; set; }
        [JsonProperty("description")] public string Description { get; set; }
        [JsonProperty("elementCount")] public int ElementCount { get; set; }
    }

    public class SepExecResult
    {
        [JsonProperty("returnValue")] public string ReturnValue { get; set; }
        [JsonProperty("logs")] public List<string> Logs { get; set; } = new List<string>();
        [JsonProperty("consoleOutput")] public string ConsoleOutput { get; set; }
        [JsonProperty("dryRun")] public bool DryRun { get; set; }
        [JsonProperty("failures")] public List<SepFailureItem> Failures { get; set; } = new List<SepFailureItem>();
        [JsonProperty("executionTimeMs")] public long ExecutionTimeMs { get; set; }
        [JsonProperty("documentTitle")] public string DocumentTitle { get; set; }
    }

    public class SepDocInfo
    {
        [JsonProperty("title")] public string Title { get; set; }
        [JsonProperty("pathName")] public string PathName { get; set; }
        [JsonProperty("isActive")] public bool IsActive { get; set; }
        [JsonProperty("isFamilyDocument")] public bool IsFamilyDocument { get; set; }
        [JsonProperty("isModified")] public bool IsModified { get; set; }
        [JsonProperty("isWorkshared")] public bool IsWorkshared { get; set; }
    }

    public class SepDocRequest
    {
        [JsonProperty("action")] public string Action { get; set; } // list, open, new_project, new_family, activate, save, save_as, close
        [JsonProperty("filePath")] public string FilePath { get; set; }
        [JsonProperty("documentTitle")] public string DocumentTitle { get; set; }
        [JsonProperty("templatePath")] public string TemplatePath { get; set; }
        [JsonProperty("activate")] public bool Activate { get; set; } = true;
        [JsonProperty("save")] public bool Save { get; set; } = false;
    }

    public class SepApiLookupRequest
    {
        [JsonProperty("query")] public string Query { get; set; }
        [JsonProperty("maxResults")] public int MaxResults { get; set; } = 30;
    }

    public class SepApiMemberInfo
    {
        [JsonProperty("type")] public string TypeName { get; set; }
        [JsonProperty("member")] public string MemberName { get; set; }
        [JsonProperty("kind")] public string Kind { get; set; }
        [JsonProperty("signature")] public string Signature { get; set; }
    }

    public class SepApiLookupResult
    {
        [JsonProperty("revitVersion")] public string RevitVersion { get; set; }
        [JsonProperty("query")] public string Query { get; set; }
        [JsonProperty("matches")] public List<SepApiMemberInfo> Matches { get; set; } = new List<SepApiMemberInfo>();
        [JsonProperty("truncated")] public bool Truncated { get; set; }
    }
}
