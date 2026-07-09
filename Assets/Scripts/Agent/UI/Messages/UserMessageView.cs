using UnityEngine.UIElements;

namespace Agent.UI.Messages
{
    /// <summary>
    /// View class for a user chat message with regenerate button and branch UI.
    /// </summary>
    public class UserMessageView : MessageViewBase
    {
        private Label ContentLabel { get; }

        public UserMessageView(string id, string content, System.Action<string, string> onRegenerate)
        {
            Root.AddToClassList("message-user");

            // Header row with branch indicator
            var headerRow = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    justifyContent = Justify.SpaceBetween,
                    alignItems = Align.Center
                }
            };

            SetupTitle("You", "user-label");
            Root.Remove(TitleLabel);
            headerRow.Add(TitleLabel);

            // Branch switch indicator (hidden until branches exist)
            var branchIndicator = new VisualElement();
            branchIndicator.AddToClassList("branch-indicator");
            branchIndicator.style.display = DisplayStyle.None;
            headerRow.Add(branchIndicator);

            var branchIcon = new Label("⿻");
            branchIcon.AddToClassList("branch-icon");
            branchIndicator.Add(branchIcon);

            var branchLabel = new Label("v1");
            branchLabel.AddToClassList("branch-label");
            branchIndicator.Add(branchLabel);

            var branchButtons = new VisualElement();
            branchButtons.AddToClassList("branch-buttons");
            branchIndicator.Add(branchButtons);

            var prevBranchBtn = new Button(() => { }) { text = "◀" };
            prevBranchBtn.AddToClassList("ds-btn");
            prevBranchBtn.AddToClassList("ds-btn--ghost");
            prevBranchBtn.AddToClassList("ds-btn--sm");
            prevBranchBtn.AddToClassList("branch-button");
            branchButtons.Add(prevBranchBtn);

            var nextBranchBtn = new Button(() => { }) { text = "▶" };
            nextBranchBtn.AddToClassList("ds-btn");
            nextBranchBtn.AddToClassList("ds-btn--ghost");
            nextBranchBtn.AddToClassList("ds-btn--sm");
            nextBranchBtn.AddToClassList("branch-button");
            branchButtons.Add(nextBranchBtn);

            Root.Add(headerRow);

            // Content
            ContentLabel = new Label(content);
            ContentLabel.AddToClassList("message-content");
            Root.Add(ContentLabel);

            // Regenerate button
            var capturedContent = content;
            var regenButton = new Button(() => onRegenerate?.Invoke(id, capturedContent))
            {
                text = "↻ Regenerate"
            };
            regenButton.AddToClassList("ds-btn");
            regenButton.AddToClassList("ds-btn--ghost");
            regenButton.AddToClassList("ds-btn--sm");
            regenButton.AddToClassList("regenerate-button");
            Root.Add(regenButton);
        }
    }
}
