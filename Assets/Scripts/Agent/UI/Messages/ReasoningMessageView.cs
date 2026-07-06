using UnityEngine.UIElements;

namespace Agent.UI.Messages
{
    /// <summary>
    /// View class for a reasoning streaming message with show/hide toggle.
    /// </summary>
    public class ReasoningMessageView : MessageViewBase, IStreamMessageView
    {
        private Label ContentLabel { get; }
        private readonly Label _toggle;

        public bool IsStreaming { get; private set; }
        
        public ReasoningMessageView(bool isStreaming = false)
        {
            IsStreaming = isStreaming;
            Root.AddToClassList("message-assistant");
            SetupTitle("Reasoning", "assistant-label");

            _toggle = new Label(" Hide reasoning");
            _toggle.AddToClassList("reasoning-toggle");
            Root.Add(_toggle);

            ContentLabel = new Label { text = string.Empty };
            ContentLabel.AddToClassList("reasoning-content");
            ContentLabel.AddToClassList("visible");
            Root.Add(ContentLabel);

            _toggle.RegisterCallback<ClickEvent>(_ => ToggleVisibility());
        }

        public void AppendContent(string delta) => ContentLabel.text += delta;
        public void SetContent(string text) => ContentLabel.text = text;
        public void FinishStreaming() => IsStreaming = false;

        private void ToggleVisibility()
        {
            var isVisible = ContentLabel.ClassListContains("visible");
            if (isVisible)
            {
                ContentLabel.RemoveFromClassList("visible");
                _toggle.text = " Show reasoning";
            }
            else
            {
                ContentLabel.AddToClassList("visible");
                _toggle.text = " Hide reasoning";
            }
        }
    }
}
