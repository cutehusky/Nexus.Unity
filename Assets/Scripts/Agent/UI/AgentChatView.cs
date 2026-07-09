using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Agent.UI.Messages;
using UnityEngine;
using UnityEngine.UIElements;

namespace Agent.UI
{
    /// <summary>
    /// View component in the MVP architecture.
    /// Tracks all messages in a single dictionary of MessageViewBase,
    /// using type checks (is operator) for streaming operations.
    /// Has no knowledge of Agent or business logic.
    /// </summary>
    public class AgentChatView
    {
        // ── Events raised for the Presenter ──
        public event Action<string> SendRequested;
        public event Action<string, string> RegenerateRequested;
        public event Action CancelRequested;
        public event Action ClearSessionRequested;

        private readonly bool _autoScrollToBottom;

        // UI Toolkit elements
        private ScrollView _messagesListView;
        private TextField _inputField;
        private Button _sendButton;
        private Button _stopButton;

        // Single dictionary tracking all messages by ID
        private readonly Dictionary<string, MessageViewBase> _messageViewsTracking = new();

        // Separate tracking for user messages (needed for regeneration element removal)
        private readonly Dictionary<string, VisualElement> _userMessageElementsTracking = new();
        
        private readonly AgentChatManager _manager;

        public AgentChatView(AgentChatManager manager, bool autoScrollToBottom = true)
        {
            _autoScrollToBottom = autoScrollToBottom;
            _manager = manager;
        }

        // ── Initialization ──

        public void Initialize(UIDocument uiDocument)
        {
            var root = uiDocument?.rootVisualElement;
            if (root == null)
            {
                Debug.LogError("[AgentChatView] UIDocument root is null.");
                return;
            }

            var chatWindow = root.Q<VisualElement>(className: "chat-window");
            if (chatWindow == null)
            {
                Debug.LogError("[AgentChatView] Chat window element not found. Check UXML template.");
                return;
            }

            _messagesListView = chatWindow.Q<ScrollView>("MessageList");
            _inputField = root.Q<TextField>("InputField");
            _sendButton = root.Q<Button>("SendButton");
            _stopButton = root.Q<Button>("StopButton");

            if (_messagesListView == null || _inputField == null || _sendButton == null || _stopButton == null)
            {
                Debug.LogError("[AgentChatView] Missing required UI elements. Check UXML template.");
                return;
            }
            
            _sendButton.clicked += OnSendClicked;
            _stopButton.clicked += OnStopClicked;
            _inputField.RegisterCallback<KeyDownEvent>(OnInputKeyDown);
            _inputField.RegisterValueChangedCallback(_ => UpdateSendButtonState());

            UpdateSendButtonState();
            ResetMessagesList();
        }

        public void Shutdown()
        {
            if (_sendButton != null)
                _sendButton.clicked -= OnSendClicked;
            if (_stopButton != null)
                _stopButton.clicked -= OnStopClicked;
            if (_inputField != null)
                _inputField.UnregisterCallback<KeyDownEvent>(OnInputKeyDown);
        }

        private void ResetMessagesList()
        {
            _messageViewsTracking.Clear();
            _userMessageElementsTracking.Clear();
            _messagesListView.Clear();
        }

        private void OnSendClicked()
        {
            var text = _inputField?.value?.Trim();
            if (string.IsNullOrEmpty(text)) return;
            _inputField.SetValueWithoutNotify(string.Empty);
            _inputField.Focus();
            SendRequested?.Invoke(text);
        }

        private void OnStopClicked()
        {
            CancelRequested?.Invoke();
        }

        private void OnInputKeyDown(KeyDownEvent evt)
        {
            if (evt.keyCode is not (KeyCode.Return or KeyCode.KeypadEnter)) 
                return;
            OnSendClicked();
            evt.StopPropagation();
        }

        // ── Public API ──

        public void FocusInput() => _inputField?.Focus();

        /// <summary>
        /// Toggles UI state between idle and processing (streaming) modes.
        /// When processing, the Stop button is shown and the Send button is disabled.
        /// When idle, the Stop button is hidden and the Send button is enabled.
        /// </summary>
        public void SetProcessing(bool isProcessing)
        {
            if (_sendButton != null)
                _sendButton.SetEnabled(!isProcessing);
            if (_stopButton != null)
                _stopButton.style.display = isProcessing ? DisplayStyle.Flex : DisplayStyle.None;
            if (_inputField != null)
                _inputField.SetEnabled(!isProcessing);
        }

        public void ClearMessages()
        {
            ResetMessagesList();
        }

        public void ClearStreamingMessages()
        {
            // Remove only streaming-type views from tracking
            var keysToRemove = (from kvp in _messageViewsTracking where kvp.Value is IStreamMessageView { IsStreaming: true } select kvp.Key).ToList();
            foreach (var key in keysToRemove)
                _messageViewsTracking.Remove(key);
        }

        public void ScrollToBottom()
        {
            if (!_autoScrollToBottom)
                return;
            _manager.StartCoroutine(ScrollToBottomNextFrame());
        }
        
        private IEnumerator ScrollToBottomNextFrame()
        {
            // Wait until the end of the frame so UI Toolkit calculates the new size
            yield return new WaitForEndOfFrame();

            // Target the vertical scroller component
            Scroller scroller = _messagesListView.verticalScroller;

            // Set value to highValue to snap directly to the bottom
            scroller.value = scroller.highValue;
        }

        // ── Message Construction ──

        public void AddUserMessage(string id, string content)
        {
            var msg = new UserMessageView(id, content, (msgId, text) =>
                RegenerateRequested?.Invoke(msgId, text));
            _messageViewsTracking[id] = msg;
            _userMessageElementsTracking[id] = msg.Root;
            AppendNewMessage(msg.Root);
        }

        public void AddSystemNotificationMessage(string text)
        {
            var msg = new SystemMessageView(text);
            AppendNewMessage(msg.Root);
        }

        public void AddErrorMessage(string text)
        {
            var msg = new ErrorMessageView(text);
            AppendNewMessage(msg.Root);
        }

        public void StartAssistantEntry(string msgId)
        {
            var msg = new AssistantMessageView();
            _messageViewsTracking[msgId] = msg;
            AppendNewMessage(msg.Root);
        }

        public void AppendToAssistantEntry(string msgId, string delta)
        {
            if (_messageViewsTracking.TryGetValue(msgId, out var view) && view is AssistantMessageView assistant)
                assistant.AppendContent(delta);
        }

        public void StartReasoningEntry(string msgId)
        {
            var msg = new ReasoningMessageView();
            _messageViewsTracking[msgId] = msg;
            AppendNewMessage(msg.Root);
        }

        public void AppendToReasoningEntry(string msgId, string delta)
        {
            if (_messageViewsTracking.TryGetValue(msgId, out var view) && view is ReasoningMessageView reasoning)
                reasoning.AppendContent(delta);
        }

        public void AddToolCallEntry(string toolCallId, string toolName)
        {
            if (_messageViewsTracking.ContainsKey(toolCallId)) return;
            var msg = new ToolCallMessageView(toolCallId, toolName);
            _messageViewsTracking[toolCallId] = msg;
            AppendNewMessage(msg.Root);
        }

        public void AppendToToolCallArgs(string toolCallId, string delta)
        {
            if (_messageViewsTracking.TryGetValue(toolCallId, out var view) && view is ToolCallMessageView tool)
                tool.AppendArgs(delta);
        }

        public void SetToolCallResult(string toolCallId, string result)
        {
            if (_messageViewsTracking.TryGetValue(toolCallId, out var view) && view is ToolCallMessageView tool)
                tool.SetResult(result);
        }

        /// <summary>
        /// Shows interactive interrupt controls on an existing tool call entry.
        /// The user can approve/deny (for "confirmation" interrupts),
        /// click option buttons (for "select_option" interrupts),
        /// provide input (for "tool_call" / "input_required" interrupts),
        /// or edit parameters in a schema-driven form (for "tool_call" with responseSchema).
        /// </summary>
        /// <param name="toolCallId">The tool call ID to target.</param>
        /// <param name="reason">Interrupt reason (e.g., "confirmation", "select_option", "tool_call", "input_required").</param>
        /// <param name="message">Optional prompt message.</param>
        /// <param name="options">Optional list of options for selection mode.</param>
        /// <param name="onResolved">Callback invoked with (approved, inputText) on user response.</param>
        /// <param name="responseSchema">
        /// Optional JSON Schema describing expected parameter structure.
        /// When provided for "tool_call" interrupts, builds editable form fields.
        /// </param>
        /// <param name="currentArgsJson">
        /// The current LLM-generated arguments as a JSON string.
        /// Used to pre-fill form fields when responseSchema is provided.
        /// </param>
        /// <param name="allowOther">
        /// Whether to show an "Other" option that lets the user type a custom value.
        /// Only applies when <paramref name="options"/> is provided.
        /// </param>
        /// <param name="multiSelect">
        /// Whether the user can select multiple options (checkbox mode).
        /// </param>
        /// <returns>True if the tool call entry was found and controls were shown.</returns>
        public bool ShowToolCallInterrupt(
            string toolCallId,
            string reason,
            string message,
            string[] options,
            Action<bool, string> onResolved,
            IReadOnlyDictionary<string, object> responseSchema = null,
            string currentArgsJson = null,
            bool allowOther = false,
            bool multiSelect = false)
        {
            if (!_messageViewsTracking.TryGetValue(toolCallId, out var view) || view is not ToolCallMessageView tool)
                return false;

            tool.ShowInterruptControls(reason, message, options, onResolved, responseSchema, currentArgsJson, allowOther, multiSelect);
            return true;
        }

        public void RemoveMessagesAfterUserMessage(string userMsgId)
        {
            if (!_userMessageElementsTracking.TryGetValue(userMsgId, out var userElement)) return;

            var container = _messagesListView.contentContainer;
            var msgIndex = container.IndexOf(userElement);
            if (msgIndex < 0) return;

            var toRemove = container.Children().Where(child => container.IndexOf(child) > msgIndex).ToList();
            foreach (var child in toRemove)
                container.Remove(child);
        }

        // ── Internal Helpers ──

        private void UpdateSendButtonState()
        {
            if (_sendButton != null && _inputField != null)
                _sendButton.SetEnabled(!string.IsNullOrWhiteSpace(_inputField.value));
        }

        private void AppendNewMessage(VisualElement element)
        {
            _messagesListView.Add(element);
        }
    }
}
