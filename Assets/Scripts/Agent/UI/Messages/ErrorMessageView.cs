using UnityEngine;
using UnityEngine.UIElements;

namespace Agent.UI.Messages
{
    /// <summary>
    /// View class for an error chat message.
    /// </summary>
    public class ErrorMessageView : MessageViewBase
    {
        private Label ContentLabel { get; }

        public ErrorMessageView(string text)
        {
            Root.AddToClassList("message-error");
            SetupTitle("Error");

            TitleLabel.style.color = new StyleColor(Color.red);

            ContentLabel = new Label(text);
            ContentLabel.AddToClassList("message-content");
            Root.Add(ContentLabel);
        }
    }
}
