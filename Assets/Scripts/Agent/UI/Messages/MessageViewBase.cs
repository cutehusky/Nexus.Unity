using UnityEngine.UIElements;

namespace Agent.UI.Messages
{
    /// <summary>
    /// Single base class for all chat message views.
    /// Provides shared container and title label only.
    /// ContentLabel is declared by each child class independently.
    /// </summary>
    public abstract class MessageViewBase
    {
        public VisualElement Root { get; }
        protected Label TitleLabel { get; private set; }

        protected MessageViewBase()
        {
            Root = new VisualElement();
            Root.AddToClassList("message-container");
        }

        /// <summary>
        /// Sets up the shared title label with the given CSS classes.
        /// </summary>
        protected void SetupTitle(string text, params string[] additionalClasses)
        {
            TitleLabel = new Label(text);
            TitleLabel.AddToClassList("message-label");
            foreach (var cls in additionalClasses)
                TitleLabel.AddToClassList(cls);
            Root.Add(TitleLabel);
        }
    }
}
