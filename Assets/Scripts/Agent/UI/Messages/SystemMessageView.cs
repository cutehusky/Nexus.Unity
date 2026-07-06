using UnityEngine.UIElements;

namespace Agent.UI.Messages
{
    /// <summary>
    /// View class for a system chat message.
    /// </summary>
    public class SystemMessageView : MessageViewBase
    {
        private Label ContentLabel { get; }

        public SystemMessageView(string text)
        {
            Root.AddToClassList("message-assistant");
            SetupTitle("System", "assistant-label");

            ContentLabel = new Label(text);
            ContentLabel.AddToClassList("message-content");
            Root.Add(ContentLabel);
        }
    }
}
