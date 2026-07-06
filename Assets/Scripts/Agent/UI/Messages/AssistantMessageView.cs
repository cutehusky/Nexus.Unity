using UnityEngine.UIElements;

namespace Agent.UI.Messages
{
    /// <summary>
    /// View class for an assistant streaming chat message.
    /// </summary>
    public class AssistantMessageView : MessageViewBase, IStreamMessageView
    {
        private Label ContentLabel { get; }
        
        public bool IsStreaming { get; private set; }

        public AssistantMessageView(bool isStreaming = false)
        {
            IsStreaming = isStreaming;
            Root.AddToClassList("message-assistant");
            SetupTitle("Assistant", "assistant-label");

            ContentLabel = new Label { text = string.Empty };
            ContentLabel.AddToClassList("message-content");
            Root.Add(ContentLabel);
        }

        public void AppendContent(string delta) => ContentLabel.text += delta;
        public void SetContent(string text) => ContentLabel.text = text;
        public void FinishStreaming() => IsStreaming = false;
    }
}
