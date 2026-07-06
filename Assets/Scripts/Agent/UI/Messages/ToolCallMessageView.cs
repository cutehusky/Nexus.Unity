using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;

namespace Agent.UI.Messages
{
    /// <summary>
    /// View class for a tool call message with args, result display,
    /// and optional interactive interrupt controls (approve/deny/input/select).
    /// </summary>
    public class ToolCallMessageView : MessageViewBase, IStreamMessageView
    {
        private Label ArgsLabel { get; }
        private readonly Label _resultLabel;
        private readonly VisualElement _interruptContainer;
        private readonly Button _approveButton;
        private readonly Button _denyButton;
        private readonly TextField _inputField;
        private readonly Button _submitButton;
        private readonly Label _interruptPrompt;
        private readonly VisualElement _optionsContainer;
        private readonly VisualElement _inputContainer;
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

            // ── Interrupt Controls (hidden by default) ──
            _interruptContainer = new VisualElement();
            _interruptContainer.AddToClassList("interrupt-controls");
            _interruptContainer.style.display = DisplayStyle.None;

            _interruptPrompt = new Label();
            _interruptPrompt.AddToClassList("interrupt-prompt");
            _interruptContainer.Add(_interruptPrompt);

            // Approve / Deny buttons (for confirmation interrupts)
            var buttonRow = new VisualElement();
            buttonRow.AddToClassList("interrupt-button-row");

            _approveButton = new Button { text = "✓ Approve" };
            _approveButton.AddToClassList("interrupt-approve-btn");
            buttonRow.Add(_approveButton);

            _denyButton = new Button { text = "✗ Deny" };
            _denyButton.AddToClassList("interrupt-deny-btn");
            buttonRow.Add(_denyButton);

            _interruptContainer.Add(buttonRow);

            // Option buttons container (for select_option interrupts)
            _optionsContainer = new VisualElement();
            _optionsContainer.AddToClassList("interrupt-options");
            _optionsContainer.style.display = DisplayStyle.None;
            _interruptContainer.Add(_optionsContainer);

            // Input field + Submit (for input_required interrupts)
            _inputContainer = new VisualElement();
            _inputContainer.AddToClassList("interrupt-input-container");
            _inputContainer.style.display = DisplayStyle.None;

            _inputField = new TextField { multiline = false };
            _inputField.AddToClassList("interrupt-input");
            _inputContainer.Add(_inputField);

            _submitButton = new Button { text = "Submit" };
            _submitButton.AddToClassList("interrupt-submit-btn");
            _inputContainer.Add(_submitButton);

            _interruptContainer.Add(_inputContainer);

            Root.Add(_interruptContainer);
        }

        public void AppendArgs(string delta) => ArgsLabel.text += delta;
        public void SetArgs(string text) => ArgsLabel.text = text;
        public void FinishStreaming() => IsStreaming = false;

        public void SetResult(string result)
        {
            _resultLabel.text = $"→ {result}";
            _resultLabel.style.display = DisplayStyle.Flex;
        }

        // ── Interrupt UI ──

        /// <summary>
        /// Shows interactive interrupt controls on this tool call entry.
        /// For "confirmation" reason: shows Approve/Deny buttons.
        /// For "select_option" reason: shows clickable option buttons.
        /// For other reasons ("tool_call", "input_required"): shows input field + Submit.
        /// </summary>
        /// <param name="reason">Interrupt reason from <see cref="InterruptReasons"/>.</param>
        /// <param name="message">Optional prompt message to display.</param>
        /// <param name="options">Optional list of options for selection mode.</param>
        /// <param name="onResolved">Callback invoked with (approved, inputText) when user responds.</param>
        public void ShowInterruptControls(string reason, string message, string[] options, Action<bool, string> onResolved)
        {
            _interruptContainer.style.display = DisplayStyle.Flex;

            if (!string.IsNullOrEmpty(message))
                _interruptPrompt.text = message;
            else
                _interruptPrompt.text = reason switch
                {
                    "confirmation" => "Approve this action?",
                    "select_option" => "Select an option:",
                    "tool_call" => "Provide input for this tool call:",
                    "input_required" => "Input required:",
                    _ => $"Interrupt: {reason}"
                };

            if (reason == "confirmation")
            {
                ShowApproveDeny(onResolved);
            }
            else if (reason == "select_option" && options is { Length: > 0 })
            {
                ShowOptionButtons(options, onResolved);
            }
            else
            {
                ShowInputField(onResolved);
            }
        }

        private void ShowApproveDeny(Action<bool, string> onResolved)
        {
            HideAllModes();
            _approveButton.style.display = DisplayStyle.Flex;
            _denyButton.style.display = DisplayStyle.Flex;

            _approveButton.clicked += () =>
            {
                HideInterruptControls();
                onResolved(true, "approved");
            };
            _denyButton.clicked += () =>
            {
                HideInterruptControls();
                onResolved(false, "denied");
            };
        }

        private void ShowOptionButtons(string[] options, Action<bool, string> onResolved)
        {
            HideAllModes();
            _optionsContainer.style.display = DisplayStyle.Flex;

            _optionsContainer.Clear();
            foreach (var option in options)
            {
                var btn = new Button { text = option };
                btn.AddToClassList("interrupt-option-btn");
                var capturedOption = option;
                btn.clicked += () =>
                {
                    HideInterruptControls();
                    onResolved(true, capturedOption);
                };
                _optionsContainer.Add(btn);
            }
        }

        private void ShowInputField(Action<bool, string> onResolved)
        {
            HideAllModes();
            _inputContainer.style.display = DisplayStyle.Flex;

            _submitButton.clicked += () =>
            {
                var input = _inputField.value?.Trim() ?? string.Empty;
                HideInterruptControls();
                onResolved(!string.IsNullOrEmpty(input), input);
            };
        }

        private void HideAllModes()
        {
            _approveButton.style.display = DisplayStyle.None;
            _denyButton.style.display = DisplayStyle.None;
            _optionsContainer.style.display = DisplayStyle.None;
            _inputContainer.style.display = DisplayStyle.None;
        }

        private void HideInterruptControls()
        {
            HideAllModes();
            _interruptContainer.style.display = DisplayStyle.None;
        }
    }
}
