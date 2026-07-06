using System;
using System.Collections.Generic;

namespace Agent.UI.Models
{
    /// <summary>
    /// Represents a branched alternative response for a message.
    /// Pure data model — no VisualElement references.
    /// </summary>
    public class ChatBranch
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Content { get; set; } = string.Empty;
        public string? Reasoning { get; set; }
        public List<ToolCallInfo> ToolCalls { get; set; } = new();
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }
}
