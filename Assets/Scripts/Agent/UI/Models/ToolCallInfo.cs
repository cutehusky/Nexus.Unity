namespace Agent.UI.Models
{
    /// <summary>
    /// Information about a tool call shown in the UI.
    /// Pure data model — no VisualElement references.
    /// </summary>
    public class ToolCallInfo
    {
        public string ToolCallId { get; set; } = string.Empty;
        public string ToolName { get; set; } = string.Empty;
        public string Arguments { get; set; } = string.Empty;
        public string? Result { get; set; }
        public bool IsError { get; set; }
    }
}
