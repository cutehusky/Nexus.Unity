using UnityEngine.UIElements;

namespace Agent.UI.Messages
{
    /// <summary>
    /// View class for a tool call message with args and result display.
    /// Uses ArgsLabel (not ContentLabel) for streaming, plus a result label.
    /// </summary>
    public class ToolCallMessageView : MessageViewBase, IStreamMessageView
    {
        private Label ArgsLabel { get; }
        private readonly Label _resultLabel;
        public bool IsStreaming { get; private set; }

        public ToolCallMessageView(string toolCallId, string toolName, bool isStreaming = false)
        {
            IsStreaming = isStreaming;
            Root.AddToClassList("message-assistant");
            Root.name = $"toolcall-{toolCallId}";

            SetupTitle($"Tool: {toolName}", "toolcall-header");

            ArgsLabel = new Label { text = string.Empty };
            ArgsLabel.AddToClassList("toolcall-args");
            Root.Add(ArgsLabel);

            _resultLabel = new Label();
            _resultLabel.AddToClassList("toolcall-result");
            _resultLabel.style.display = DisplayStyle.None;
            Root.Add(_resultLabel);
        }

        public void AppendArgs(string delta) => ArgsLabel.text += delta;
        public void SetArgs(string text) => ArgsLabel.text = text;
        public void FinishStreaming() => IsStreaming = false;

        public void SetResult(string result)
        {
            _resultLabel.text = $"→ {result}";
            _resultLabel.style.display = DisplayStyle.Flex;
        }
    }
}
