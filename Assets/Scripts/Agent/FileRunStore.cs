using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Agent.UI.Models;
using Nexus.Core.Agent.Context;
using Nexus.Core.Agent.Messages;
using Nexus.Core.LLM;
using UnityEngine;

namespace Agent
{
    /// <summary>
    /// File-based implementation of <see cref="IRunStore"/>.
    /// Stores <see cref="RunRecord"/> instances as individual JSON files in a configurable directory.
    /// Each thread gets its own folder, and each run within that thread is a JSON file:
    /// <c>{dataDir}/{threadId}/{runId}.json</c>.
    /// Runs survive process restarts — useful for continuing conversations across sessions.
    ///
    /// <para>Supports run branching via <see cref="RunRecord.ParentRunId"/> and
    /// message aggregation across the parent chain.</para>
    /// </summary>
    public sealed class FileRunStore : IRunStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private readonly string _dataDir;
        private readonly object _lock = new();

        /// <summary>
        /// Gets the resolved data directory path where run files are stored.
        /// </summary>
        public string DataDirectory => _dataDir;

        /// <summary>
        /// Initializes a new instance of <see cref="FileRunStore"/>.
        /// </summary>
        /// <param name="dataDir">Directory where run files are stored. Created if it doesn't exist.</param>
        public FileRunStore(string dataDir = "data/runs")
        {
            _dataDir = dataDir;
            Directory.CreateDirectory(_dataDir);
        }

        private string GetFilePath(string threadId, string runId) =>
            Path.Combine(_dataDir, SanitizeId(threadId), $"{SanitizeId(runId)}.json");

        private static string SanitizeId(string id)
        {
            var invalid = Path.GetInvalidFileNameChars();
            return string.Concat(id.Select(ch => invalid.Contains(ch) ? '_' : ch));
        }

        /// <inheritdoc />
        public Task<RunRecord> GetRunAsync(string threadId, string runId)
        {
            lock (_lock)
            {
                var path = GetFilePath(threadId, runId);
                if (!File.Exists(path))
                    return Task.FromResult<RunRecord?>(null);

                var json = File.ReadAllText(path);
                var run = DeserializeRunRecord(json);
                return Task.FromResult<RunRecord?>(run);
            }
        }

        /// <inheritdoc />
        public Task SaveRunAsync(RunRecord run)
        {
            lock (_lock)
            {
                var path = GetFilePath(run.ThreadId, run.RunId);
                var dir = Path.GetDirectoryName(path);
                if (dir != null) Directory.CreateDirectory(dir);
                var json = SerializeRunRecord(run);
                File.WriteAllText(path, json);
                return Task.CompletedTask;
            }
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<IMessage>> GetAggregatedMessagesAsync(string threadId, string runId)
        {
            lock (_lock)
            {
                var messages = new List<IMessage>();
                var chain = new List<RunRecord>();

                // Walk up the parent chain to collect all runs in order
                string? currentId = runId;
                while (currentId != null)
                {
                    var path = GetFilePath(threadId, currentId);
                    if (File.Exists(path))
                    {
                        var json = File.ReadAllText(path);
                        var run = DeserializeRunRecord(json);
                        chain.Add(run);
                        currentId = run.ParentRunId;
                        continue;
                    }
                    break;
                }

                // Reverse to get chronological order (parent first → child last)
                chain.Reverse();

                foreach (var run in chain)
                {
                    messages.AddRange(run.Messages);
                }

                return Task.FromResult<IReadOnlyList<IMessage>>(messages.AsReadOnly());
            }
        }

        /// <summary>
        /// Returns all thread IDs that have at least one saved run.
        /// </summary>
        public Task<IReadOnlyList<string>> GetThreadIdsAsync()
        {
            lock (_lock)
            {
                if (!Directory.Exists(_dataDir))
                    return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

                var threads = Directory.EnumerateDirectories(_dataDir)
                    .Select(Path.GetFileName)
                    .Where(id => !string.IsNullOrEmpty(id))
                    .ToList();

                return Task.FromResult<IReadOnlyList<string>>(threads.AsReadOnly());
            }
        }

        /// <summary>
        /// Gets the latest run ID for a given thread, or null if the thread has no runs.
        /// </summary>
        public Task<string?> GetLatestRunIdAsync(string threadId)
        {
            lock (_lock)
            {
                var threadDir = Path.Combine(_dataDir, SanitizeId(threadId));
                if (!Directory.Exists(threadDir))
                    return Task.FromResult<string?>(null);

                var latest = Directory.EnumerateFiles(threadDir, "*.json")
                    .OrderByDescending(f => f)
                    .FirstOrDefault();

                if (latest == null)
                    return Task.FromResult<string?>(null);

                var runId = Path.GetFileNameWithoutExtension(latest);
                return Task.FromResult(runId);
            }
        }

        /// <summary>
        /// Scans all threads and returns session info for each, sorted by most recent activity.
        /// Extracts display name from the first user message in each thread's latest run.
        /// </summary>
        public Task<IReadOnlyList<SessionInfo>> GetSessionsAsync()
        {
            lock (_lock)
            {
                var sessions = new List<SessionInfo>();

                if (!Directory.Exists(_dataDir))
                    return Task.FromResult<IReadOnlyList<SessionInfo>>(sessions.AsReadOnly());

                Debug.Log($"[FileRunStore] Scanning sessions in: {_dataDir}");

                foreach (var threadDir in Directory.EnumerateDirectories(_dataDir))
                {
                    var threadId = Path.GetFileName(threadDir);
                    if (string.IsNullOrEmpty(threadId))
                    {
                        Debug.LogWarning($"[FileRunStore] Skipping invalid directory: {threadDir}");
                        continue;
                    }

                    // Find the latest run file
                    var runFiles = Directory.EnumerateFiles(threadDir, "*.json")
                        .OrderByDescending(f => f)
                        .ToList();

                    if (runFiles.Count == 0)
                    {
                        Debug.LogWarning($"[FileRunStore] No run files in thread: {threadId}");
                        continue;
                    }

                    var latestRunPath = runFiles[0];
                    var latestRunId = Path.GetFileNameWithoutExtension(latestRunPath);

                    // Parse the JSON directly for session metadata
                    try
                    {
                        var json = File.ReadAllText(latestRunPath);
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;

                        int messageCount = 0;
                        DateTime lastActivity = DateTime.MinValue;
                        string? firstUserContent = null;

                        if (root.TryGetProperty("messages", out var messagesArray))
                        {
                            messageCount = messagesArray.GetArrayLength();

                            foreach (var msg in messagesArray.EnumerateArray())
                            {
                                // Track timestamp
                                if (msg.TryGetProperty("timestamp", out var tsProp) &&
                                    tsProp.ValueKind == JsonValueKind.String)
                                {
                                    if (DateTime.TryParse(tsProp.GetString(), null,
                                        System.Globalization.DateTimeStyles.RoundtripKind, out var ts))
                                    {
                                        if (ts > lastActivity)
                                            lastActivity = ts;
                                    }
                                }

                                // Capture first user message for display name
                                if (firstUserContent == null &&
                                    msg.TryGetProperty("role", out var roleProp) &&
                                    roleProp.GetString() == "user" &&
                                    msg.TryGetProperty("content", out var contentProp))
                                {
                                    firstUserContent = contentProp.GetString();
                                }
                            }
                        }

                        // Derive display name
                        var displayName = DeriveSessionName(threadId, firstUserContent);

                        Debug.Log($"[FileRunStore] Found session: {threadId} -> '{displayName}' ({messageCount} msgs)");

                        sessions.Add(new SessionInfo
                        {
                            ThreadId = threadId,
                            DisplayName = displayName,
                            LastActivity = lastActivity,
                            MessageCount = messageCount,
                            LatestRunId = latestRunId
                        });
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[FileRunStore] Failed to parse run file {latestRunPath}: {ex.Message}");
                    }
                }

                // Sort by last activity descending
                sessions.Sort((a, b) => b.LastActivity.CompareTo(a.LastActivity));
                Debug.Log($"[FileRunStore] Returning {sessions.Count} session(s)");
                return Task.FromResult<IReadOnlyList<SessionInfo>>(sessions.AsReadOnly());
            }
        }

        private static string DeriveSessionName(string threadId, string? firstUserMessage)
        {
            if (!string.IsNullOrEmpty(firstUserMessage))
            {
                var text = firstUserMessage.Replace("\r", "").Replace("\n", " ").Trim();
                return text.Length > 60 ? text[..60] + "..." : text;
            }
            return threadId.Length > 16 ? threadId[..16] + "..." : threadId;
        }

        // ── Serialization ──

        private static string SerializeRunRecord(RunRecord run)
        {
            var messagesJson = SerializeMessages(run.Messages);
            var snapshotJson = JsonSerializer.Serialize(run.State, JsonOptions);
            var checkpointJson = run.Checkpoint != null
                ? JsonSerializer.Serialize(run.Checkpoint, JsonOptions)
                : "null";

            // Build a flat JSON with messages array + state + metadata + checkpoint
            return "{"
                    + $"\"runId\": {JsonSerializer.Serialize(run.RunId)},"
                    + $"\"parentRunId\": {JsonSerializer.Serialize(run.ParentRunId)},"
                    + $"\"threadId\": {JsonSerializer.Serialize(run.ThreadId)},"
                    + $"\"isFinished\": {JsonSerializer.Serialize(run.IsFinished)},"
                    + $"\"stateSnapshot\": {snapshotJson},"
                    + $"\"checkpoint\": {checkpointJson},"
                    + $"\"messages\": {messagesJson}"
                    + "}";
//             return $$"""
//                      {
//                        "runId": {{JsonSerializer.Serialize(run.RunId)}},
//                        "parentRunId": {{JsonSerializer.Serialize(run.ParentRunId)}},
//                        "threadId": {{JsonSerializer.Serialize(run.ThreadId)}},
//                        "isFinished": {{JsonSerializer.Serialize(run.IsFinished)}},
//                        "stateSnapshot": {{snapshotJson}},
//                        "checkpoint": {{checkpointJson}},
//                        "messages": {{messagesJson}}
//                      }
//                      """;
        }

        private static RunRecord DeserializeRunRecord(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var run = new RunRecord
            {
                RunId = GetString(root, "runId") ?? "",
                ParentRunId = GetString(root, "parentRunId"),
                ThreadId = GetString(root, "threadId") ?? "",
                IsFinished = root.TryGetProperty("isFinished", out var finished) && finished.GetBoolean(),
                Messages = DeserializeMessages(root, "messages"),
            };

            if (root.TryGetProperty("stateSnapshot", out var snapshotElement))
            {
                var snapshot = JsonSerializer.Deserialize<AgentState>(
                    snapshotElement.GetRawText(), JsonOptions);
                if (snapshot != null)
                    run.State = snapshot;
            }

            if (root.TryGetProperty("checkpoint", out var checkpointElement) &&
                checkpointElement.ValueKind == JsonValueKind.Object)
            {
                var checkpoint = JsonSerializer.Deserialize<AgentCheckpoint>(
                    checkpointElement.GetRawText(), JsonOptions);
                run.Checkpoint = checkpoint;
            }

            return run;
        }

        // ── Message serialization (same approach as FileConversation) ──

        private static List<IMessage> DeserializeMessages(JsonElement root, string propertyName)
        {
            var messages = new List<IMessage>();
            if (!root.TryGetProperty(propertyName, out var array))
                return messages;

            foreach (var element in array.EnumerateArray())
            {
                var msg = DeserializeMessage(element);
                if (msg != null)
                    messages.Add(msg);
            }
            return messages;
        }

        private static IMessage? DeserializeMessage(JsonElement obj)
        {
            if (!obj.TryGetProperty("$type", out var typeProp))
                return null;

            var typeName = typeProp.GetString();

            return typeName switch
            {
                "UserTextMessage" => DeserializeUserTextMessage(obj),
                "AssistantTextMessage" => DeserializeAssistantTextMessage(obj),
                "AssistantMessage" => DeserializeAssistantMessage(obj),
                "ToolTextMessage" => DeserializeToolTextMessage(obj),
                "SubAgentTextMessage" => DeserializeSubAgentTextMessage(obj),
                "ReasoningMessage" => DeserializeReasoningMessage(obj),
                "SystemMessage" => DeserializeSystemMessage(obj),
                _ => null
            };
        }

        private static SubAgentTextMessage DeserializeSubAgentTextMessage(JsonElement obj)
        {
            return new SubAgentTextMessage
            {
                ToolCallId = GetString(obj, "toolCallId") ?? GetString(obj, "ToolCallId") ?? "",
                IsSuccess = !(obj.TryGetProperty("isSuccess", out var success) && success.ValueKind == JsonValueKind.False) &&
                            !(obj.TryGetProperty("IsSuccess", out var success2) && success2.ValueKind == JsonValueKind.False),
                Content = GetString(obj, "content") ?? "",
                Error = GetString(obj, "error") ?? GetString(obj, "Error"),
                SubAgentId = GetString(obj, "subAgentId") ?? GetString(obj, "SubAgentId") ?? "",
                SubThreadId = GetString(obj, "subThreadId") ?? GetString(obj, "SubThreadId") ?? "",
                Id = GetString(obj, "id") ?? Guid.NewGuid().ToString("N"),
                Timestamp = TryGetDateTime(obj, "timestamp") ?? DateTime.UtcNow,
            };
        }

        private static ReasoningMessage DeserializeReasoningMessage(JsonElement obj)
        {
            return new ReasoningMessage
            {
                Content = GetString(obj, "content") ?? "",
                Id = GetString(obj, "id") ?? Guid.NewGuid().ToString("N"),
                Timestamp = TryGetDateTime(obj, "timestamp") ?? DateTime.UtcNow,
            };
        }

        private static SystemMessage DeserializeSystemMessage(JsonElement obj)
        {
            return new SystemMessage
            {
                Content = GetString(obj, "content") ?? "",
                Id = GetString(obj, "id") ?? Guid.NewGuid().ToString("N"),
                Timestamp = TryGetDateTime(obj, "timestamp") ?? DateTime.UtcNow,
            };
        }

        private static UserTextMessage DeserializeUserTextMessage(JsonElement obj)
        {
            return new UserTextMessage
            {
                Content = GetString(obj, "content") ?? "",
                Id = GetString(obj, "id") ?? Guid.NewGuid().ToString("N"),
                Timestamp = TryGetDateTime(obj, "timestamp") ?? DateTime.UtcNow,
            };
        }

        private static AssistantTextMessage DeserializeAssistantTextMessage(JsonElement obj)
        {
            return new AssistantTextMessage
            {
                Content = GetString(obj, "content") ?? "",
                Id = GetString(obj, "id") ?? Guid.NewGuid().ToString("N"),
                Timestamp = TryGetDateTime(obj, "timestamp") ?? DateTime.UtcNow,
            };
        }

        private static AssistantMessage DeserializeAssistantMessage(JsonElement obj)
        {
            var msg = new AssistantMessage
            {
                Id = GetString(obj, "id") ?? Guid.NewGuid().ToString("N"),
                Timestamp = TryGetDateTime(obj, "timestamp") ?? DateTime.UtcNow,
            };

            if (obj.TryGetProperty("toolCalls", out var tcArray) || obj.TryGetProperty("ToolCalls", out tcArray))
            {
                var calls = new List<LlmToolCall>();
                foreach (var tc in tcArray.EnumerateArray())
                {
                    calls.Add(new LlmToolCall
                    {
                        Id = GetString(tc, "id") ?? "",
                        FunctionName = GetString(tc, "functionName") ?? GetString(tc, "FunctionName") ?? "",
                        FunctionArguments = GetString(tc, "functionArguments") ?? GetString(tc, "FunctionArguments") ?? "{}",
                    });
                }
                if (calls.Count > 0)
                    msg = new AssistantMessage
                    {
                        Id = msg.Id,
                        Timestamp = msg.Timestamp,
                        ToolCalls = calls.AsReadOnly(),
                    };
            }

            return msg;
        }

        private static ToolTextMessage DeserializeToolTextMessage(JsonElement obj)
        {
            return new ToolTextMessage
            {
                ToolCallId = GetString(obj, "toolCallId") ?? GetString(obj, "ToolCallId") ?? "",
                IsSuccess = !(obj.TryGetProperty("isSuccess", out var success) && success.ValueKind == JsonValueKind.False) &&
                            !(obj.TryGetProperty("IsSuccess", out var success2) && success2.ValueKind == JsonValueKind.False),
                Content = GetString(obj, "content") ?? "",
                Error = GetString(obj, "error") ?? GetString(obj, "Error"),
                Id = GetString(obj, "id") ?? Guid.NewGuid().ToString("N"),
                Timestamp = TryGetDateTime(obj, "timestamp") ?? DateTime.UtcNow,
            };
        }

        private static string SerializeMessages(IReadOnlyList<IMessage> messages)
        {
            using var stream = new MemoryStream();
            using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });

            writer.WriteStartArray();
            foreach (var msg in messages)
            {
                WriteMessage(writer, msg);
            }
            writer.WriteEndArray();
            writer.Flush();

            stream.Position = 0;
            return new StreamReader(stream).ReadToEnd();
        }

        private static void WriteMessage(Utf8JsonWriter writer, IMessage message)
        {
            writer.WriteStartObject();

            writer.WriteString("$type", message.GetType().Name);
            writer.WriteString("id", message.Id);
            writer.WriteString("role", message.Role.ToString());
            writer.WriteString("timestamp", message.Timestamp.ToString("O"));

            switch (message)
            {
                case UserTextMessage utm:
                    writer.WriteString("content", utm.Content);
                    break;

                case AssistantTextMessage atm :
                    if (!string.IsNullOrEmpty(atm.Content))
                        writer.WriteString("content", atm.Content);
                    if (atm.ToolCalls is { Count: > 0 })
                    {
                        writer.WriteStartArray("toolCalls");
                        foreach (var tc in atm.ToolCalls)
                        {
                            writer.WriteStartObject();
                            writer.WriteString("id", tc.Id);
                            writer.WriteString("functionName", tc.FunctionName);
                            writer.WriteString("functionArguments", tc.FunctionArguments);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                    }
                    break;
                
                case AssistantMessage am:
                    if (am.ToolCalls is { Count: > 0 })
                    {
                        writer.WriteStartArray("toolCalls");
                        foreach (var tc in am.ToolCalls)
                        {
                            writer.WriteStartObject();
                            writer.WriteString("id", tc.Id);
                            writer.WriteString("functionName", tc.FunctionName);
                            writer.WriteString("functionArguments", tc.FunctionArguments);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                    }
                    break;

                case ReasoningMessage rm:
                    writer.WriteString("content", rm.Content);
                    break;

                case SystemMessage sm:
                    writer.WriteString("content", sm.Content);
                    break;
                
                case ToolTextMessage ttm:
                    writer.WriteString("toolCallId", ttm.ToolCallId);
                    writer.WriteBoolean("isSuccess", ttm.IsSuccess);
                    writer.WriteString("content", ttm.Content);
                    if (ttm.Error != null)
                        writer.WriteString("error", ttm.Error);
                    break;
                
                case SubAgentTextMessage satm:
                    writer.WriteString("toolCallId", satm.ToolCallId);
                    writer.WriteBoolean("isSuccess", satm.IsSuccess);
                    writer.WriteString("content", satm.Content);
                    if (satm.Error != null)
                        writer.WriteString("error", satm.Error);
                    writer.WriteString("subAgentId", satm.SubAgentId);
                    writer.WriteString("subThreadId", satm.SubThreadId);
                    break;
                
                case SubAgentMessage sam:
                    writer.WriteString("toolCallId", sam.ToolCallId);
                    writer.WriteBoolean("isSuccess", sam.IsSuccess);
                    if (sam.Error != null)
                        writer.WriteString("error", sam.Error);
                    writer.WriteString("subAgentId", sam.SubAgentId);
                    writer.WriteString("subThreadId", sam.SubThreadId);
                    break;
                
                case ToolMessage ttm:
                    writer.WriteString("toolCallId", ttm.ToolCallId);
                    writer.WriteBoolean("isSuccess", ttm.IsSuccess);
                    if (ttm.Error != null)
                        writer.WriteString("error", ttm.Error);
                    break;

            }

            writer.WriteEndObject();
        }

        // ── Helpers ──

        private static string? GetString(JsonElement obj, string propertyName)
        {
            if (obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
                return prop.GetString();
            return null;
        }

        private static DateTime? TryGetDateTime(JsonElement obj, string propertyName)
        {
            if (obj.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                if (DateTime.TryParse(prop.GetString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
                    return dt;
            }
            return null;
        }
    }
}
