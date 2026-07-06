using System;
using System.Collections.Generic;

namespace Agent.UI.Models
{
    /// <summary>
    /// Represents a single entry in the chat message history.
    /// Pure data model — no VisualElement references.
    /// </summary>
    public class ChatEntry
    {
        public string Id { get; init; }
        public string Role { get; set; } // "user", "assistant", "reasoning", "tool"
        public string Content { get; set; } = string.Empty;
        public List<ToolCallInfo> ToolCalls { get; set; } = new();
        public string? Reasoning { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        // Branching data
        public List<ChatBranch> Branches { get; set; } = new();
        public int ActiveBranchIndex { get; set; } = -1; // -1 = original
    }
}
