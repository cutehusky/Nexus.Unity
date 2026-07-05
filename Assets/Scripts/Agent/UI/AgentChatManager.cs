using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexus.Core.Agent;
using Nexus.Core.Agent.Event;
using Nexus.Core.Agent.Messages;
using UnityEngine;
using UnityEngine.UIElements;

namespace Agent.UI
{
    /// <summary>
    /// Represents a single entry in the chat message history.
    /// </summary>
    public class ChatEntry
    {
        public string Id { get; init; }
        public string Role { get; set; } // "user", "assistant", "reasoning", "tool"
        public string Content { get; set; } = string.Empty;
        public List<ToolCallInfo> ToolCalls { get; set; } = new();
        public string? Reasoning { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        // Branching data
        public List<ChatBranch> Branches { get; set; } = new();
        public int ActiveBranchIndex { get; set; } = -1; // -1 = original

        // UI element references (for streaming update)
        public VisualElement RootElement { get; set; }
        public Label ContentLabel { get; set; }
    }

    /// <summary>
    /// Information about a tool call shown in the UI.
    /// </summary>
    public class ToolCallInfo
    {
        public string ToolCallId { get; set; } = string.Empty;
        public string ToolName { get; set; } = string.Empty;
        public string Arguments { get; set; } = string.Empty;
        public string? Result { get; set; }
        public bool IsError { get; set; }
        public VisualElement RootElement { get; set; }
    }

    /// <summary>
    /// Represents a branched alternative response for a message.
    /// </summary>
    public class ChatBranch
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Content { get; set; } = string.Empty;
        public string? Reasoning { get; set; }
        public List<ToolCallInfo> ToolCalls { get; set; } = new();
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// UI Toolkit chat manager for the VRM agent.
    /// Provides streaming display, branching, regenerate, tool call and reasoning views.
    /// 
    /// Attach to a GameObject with a UIDocument component.
    /// Reference AgentChatWindow.uxml as the UIDocument's source.
    /// </summary>
    public class AgentChatManager : MonoBehaviour
    {
        [Header("UIDocument Reference")]
        [SerializeField] private UIDocument _uiDocument;

        [Header("Agent References")]
        [SerializeField] private Agent agent;
        [SerializeField] private VrmController _vrmController;

        [Header("Settings")]
        [SerializeField] private int _maxHistoryLength = 100;
        [SerializeField] private bool _autoScrollToBottom = true;

        // UI Toolkit elements
        private ScrollView _messageList;
        private TextField _inputField;
        private Button _sendButton;
        private VisualElement _streamingIndicator;
        private Label _scrollTarget;

        // State
        private readonly Dictionary<string, ChatEntry> _contentEntries = new();    // msgId → assistant chat entry
        private readonly Dictionary<string, ChatEntry> _reasoningEntries = new();  // msgId → reasoning entry
        private readonly Dictionary<string, ChatEntry> _toolCallEntries = new();   // ToolCallId → tool call entry
        private CancellationTokenSource _cts;
        private bool _isProcessing;

        // Visual tree asset for building entries
        private VisualTreeAsset _messageTemplate;

        // Known style class constants
        private const string ChatWindowClass = "chat-window";
        private const string MsgContainerClass = "message-container";
        private const string MsgUserClass = "message-user";
        private const string MsgAssistantClass = "message-assistant";
        private const string MsgErrorClass = "message-error";
        private const string MsgLabelClass = "message-label";
        private const string MsgContentClass = "message-content";
        private const string UserLabelClass = "user-label";
        private const string AssistantLabelClass = "assistant-label";

        private void Awake()
        {
            if (_uiDocument == null)
                _uiDocument = GetComponent<UIDocument>();

            if (agent == null)
                agent = FindFirstObjectByType<Agent>();

            if (_vrmController == null)
                _vrmController = FindFirstObjectByType<VrmController>();
        }

        private void OnEnable()
        {
            var root = _uiDocument?.rootVisualElement;
            if (root == null)
            {
                Debug.LogError("[AgentChatManager] UIDocument root is null. Assign UIDocument in Inspector.");
                return;
            }

            // Query elements within the chat window panel
            var chatWindow = root.Q<VisualElement>(className: ChatWindowClass);
            if (chatWindow == null) chatWindow = root;

            _messageList = chatWindow.Q<ScrollView>("MessageList");
            _inputField = root.Q<TextField>("InputField");
            _sendButton = root.Q<Button>("SendButton");

            if (_messageList == null || _inputField == null || _sendButton == null)
            {
                Debug.LogError("[AgentChatManager] Missing required UI elements. Check UXML template.");
                throw new InvalidOperationException("Missing required UI elements in AgentChatManager.");
            }
            
            // Add empty scroll target label at the bottom of the message list
            SetMessagesListView();

            // Wire events
            _sendButton.clicked += OnSendClicked;
            _inputField.RegisterCallback<KeyDownEvent>(OnInputKeyDown);
            _inputField.RegisterValueChangedCallback(_ => UpdateSendButtonState());

            // Show welcome message
            WelcomeMessage();

            UpdateSendButtonState();
        }
        
        private void WelcomeMessage()
        {
            var msg = "Welcome! Type a message to begin.";
            if (agent != null)
            {
                msg += $"\nAgent: {agent.AgentName} ({agent.AgentId}), Model: {agent.Model}";
                msg += "\nTool: \n";
                msg = agent.Tools.Aggregate(msg, (current, tool) => current + $"- {tool.Name}: {tool.Description}\n");
            }
            AddSystemMessage(msg);
        }

        private void OnDisable()
        {
            _cts?.Cancel();
            _cts?.Dispose();

            if (_sendButton != null)
                _sendButton.clicked -= OnSendClicked;

            if (_inputField != null)
                _inputField.UnregisterCallback<KeyDownEvent>(OnInputKeyDown);
        }

        #region Public API

        /// <summary>
        /// Clears all messages and starts a fresh session.
        /// </summary>
        public void ClearSession()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();

            _contentEntries.Clear();
            _reasoningEntries.Clear();
            _toolCallEntries.Clear();
            _isProcessing = false;

            SetMessagesListView();

            AddSystemMessage("Session cleared. Start a new conversation.");
            UpdateSendButtonState();
        }
        
        private void SetMessagesListView()
        {
            _messageList.Clear();
            _scrollTarget = new Label
            {
                name = "ScrollTarget",
                style =
                {
                    height = 1
                }
            };
            _messageList.Add(_scrollTarget);
        }

        /// <summary>
        /// Cancels the current streaming response.
        /// </summary>
        public void CancelStreaming()
        {
            _cts?.Cancel();
        }

        /// <summary>
        /// Regenerates the last assistant response.
        /// Re-sends the conversation up to the last user message.
        /// </summary>
        public async void RegenerateLastResponse(
            string msgId // must user message ID to find the last user message
        )
        {
            if (_isProcessing || agent == null) return;

            var userEntry = _messageList.contentContainer
                .Children()
                .Select(e => e.userData as ChatEntry)
                .FirstOrDefault(entry => entry is { Role: "user" } && entry.Id == msgId);
            if (userEntry == null) return;

            var msgIndex = _messageList.contentContainer.IndexOf(userEntry.RootElement);
            if (msgIndex < 0) return;
            
            // Remove all messages the selected user message and after (assistant responses, reasoning, tool calls)
            var toRemove = _messageList.contentContainer.Children().Skip(msgIndex + 1).ToList();
            foreach (var child in toRemove)
            {
                _messageList.contentContainer.Remove(child);
            }
            await SendMessageToAgent(userEntry.Content);
        }

        #endregion

        #region UI Event Handlers

        private void OnSendClicked()
        {
            if (_isProcessing) return;

            var text = _inputField?.value?.Trim();
            if (string.IsNullOrEmpty(text)) return;

            _inputField.SetValueWithoutNotify(string.Empty);
            _inputField.Focus();

            // Fire-and-forget the async send
            _ = SendMessageToAgent(text);
        }

        private void OnInputKeyDown(KeyDownEvent evt)
        {
            if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter)
            {
                OnSendClicked();
                evt.StopPropagation();
            }
        }

        private void UpdateSendButtonState()
        {
            if (_sendButton != null && _inputField != null)
            {
                _sendButton.SetEnabled(!_isProcessing && !string.IsNullOrWhiteSpace(_inputField.value));
            }
        }

        #endregion

        #region Agent Communication

        private async Task SendMessageToAgent(string message)
        {
            if (agent == null)
            {
                AddErrorMessage("Startup component not found.");
                return;
            }

            _isProcessing = true;
            UpdateSendButtonState();
            RemoveStreamingIndicator();

            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();

            try
            {
                var threadId = "default-thread";

                var userMessage = new UserTextMessage
                {
                    Content = message
                };
                var runInput = new AgentRunInput
                {
                    RunId = Guid.NewGuid().ToString("N"),
                    InputMessages = new [] { userMessage }
                };

                
                // Add user message
                AddUserMessage(userMessage);
                
                var eventStream = agent.StreamAgentEventsAsync(threadId, runInput, _cts.Token);
                if (eventStream == null)
                {
                    AddSystemMessage("\n[Agent not initialized.]");
                    return;
                }

                await foreach (var evt in eventStream)
                {
                    HandleStreamEvent(evt);
                }
            }
            catch (OperationCanceledException)
            {
                AddSystemMessage("\n(Cancelled)");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AgentChatManager] Error: {ex.Message}");
                AddSystemMessage($"\n<color=red>Error: {ex.Message}</color>");
            }
            finally
            {
                _isProcessing = false;
                _inputField?.Focus();
                FinalizeAllStreamingEntries();
                UpdateSendButtonState();
            }
        }

        /// <summary>
        /// Processes a stream event from the agent and updates the UI.
        /// Called from Startup.ProcessUserMessageAsync or directly.
        /// </summary>
        public void HandleStreamEvent(IEvent evt)
        {
            switch (evt)
            {
                case TextMessageStart start:
                    StartChatStreamingEntry(start.MessageId);
                    break;
                
                case TextMessageContent content:
                    AppendToContentStreamingEntry(content.MessageId, content.Delta);
                    break;

                case TextMessageChunk chunk when chunk.Delta is { Length: > 0 }:
                    AppendToContentStreamingEntry(chunk.MessageId, chunk.Delta);
                    break;
                
                case TextMessageEnd end:
                    FinalizeContentStreamingEntry(end.MessageId);
                    break;

                case ReasoningMessageStart rStart:
                    StartReasoningStreamingEntry(rStart.MessageId);
                    break;

                case ReasoningMessageChunk rChunk when rChunk.Delta is { Length: > 0 }:
                    AppendToReasoningStreamEntry(rChunk.MessageId, rChunk.Delta);
                    break;

                case ReasoningMessageEnd rEnd:
                    FinalizeReasoningStreamingEntry(rEnd.MessageId);
                    break;

                case ToolCallStart toolStart:
                    AddToolCallEntry(toolStart.ToolCallId, toolStart.ToolCallName);
                    break;

                case ToolCallArgs toolArgs:
                    AppendToToolCallArgs(toolArgs.ToolCallId, toolArgs.Delta);
                    break;

                case ToolCallResult toolResult:
                    SetToolCallResult(toolResult.ToolCallId, toolResult.Content);
                    break;

                case RunError error:
                    AddSystemMessage($"<color=red>Error: {error.Message}</color>");
                    break;

                case StepStarted step:
                    Debug.Log($"[AgentChat] Step {step.StepName}");
                    break;
            }

            // Auto-scroll to the scroll target label at the bottom
            if (_autoScrollToBottom && _scrollTarget != null)
                _messageList.ScrollTo(_scrollTarget);
        }

        #endregion

        #region UI Construction

        private void AddUserMessage(
            UserTextMessage userMessage
        )
        {
            var entry = new ChatEntry
            {
                Id = userMessage.Id,
                Role = "user",
                Content = userMessage.Content
            };

            var container = new VisualElement();
            container.AddToClassList(MsgContainerClass);
            container.AddToClassList(MsgUserClass);

            // Header row with role label and branch indicator
            var headerRow = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    justifyContent = Justify.SpaceBetween,
                    alignItems = Align.Center
                }
            };

            var label = new Label("You");
            label.AddToClassList(MsgLabelClass);
            label.AddToClassList(UserLabelClass);
            headerRow.Add(label);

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
            prevBranchBtn.AddToClassList("branch-button");
            branchButtons.Add(prevBranchBtn);

            var nextBranchBtn = new Button(() => { }) { text = "▶" };
            nextBranchBtn.AddToClassList("branch-button");
            branchButtons.Add(nextBranchBtn);

            container.Add(headerRow);

            // Content
            var content = new Label(userMessage.Content);
            content.AddToClassList(MsgContentClass);
            container.Add(content);

            // Footer row with regenerate button
            var regenButton = new Button(() => RegenerateLastResponse(userMessage.Id))
            {
                text = "↻ Regenerate"
            };
            regenButton.AddToClassList("regenerate-button");
            container.Add(regenButton);

            entry.RootElement = container;
            entry.ContentLabel = content;
            container.userData = entry; // Store reference for future updates

            AppendNewMessageToMessageList(entry);
        }

        private void AddSystemMessage(string text)
        {
            var container = new VisualElement();
            container.AddToClassList(MsgContainerClass);
            container.AddToClassList(MsgAssistantClass);

            var label = new Label("System");
            label.AddToClassList(MsgLabelClass);
            label.AddToClassList(AssistantLabelClass);
            container.Add(label);

            var content = new Label(text);
            content.AddToClassList(MsgContentClass);
            container.Add(content);

            AppendNewMessageToMessageList(container);
        }

        private void AddErrorMessage(string text)
        {
            var container = new VisualElement();
            container.AddToClassList(MsgContainerClass);
            container.AddToClassList(MsgErrorClass);

            var label = new Label("Error");
            label.AddToClassList(MsgLabelClass);
            label.style.color = new StyleColor(Color.red);
            container.Add(label);

            var content = new Label(text);
            content.AddToClassList(MsgContentClass);
            container.Add(content);
            
            AppendNewMessageToMessageList(container);
        }

        private void StartChatStreamingEntry(
            string msgId)
        {
            var entry = new ChatEntry
            {
                Id = msgId,
                Role = "assistant",
                Content = string.Empty
            };

            var container = new VisualElement();
            container.AddToClassList(MsgContainerClass);
            container.AddToClassList(MsgAssistantClass);

            // Role label
            var roleLabel = new Label("Assistant");
            roleLabel.AddToClassList(MsgLabelClass);
            roleLabel.AddToClassList(AssistantLabelClass);
            container.Add(roleLabel);

            // Content area (updated during streaming)
            var content = new Label();
            content.AddToClassList(MsgContentClass);
            content.text = string.Empty;
            container.Add(content);

            entry.RootElement = container;
            entry.ContentLabel = content;
            container.userData = entry; // Store reference for future updates
            _contentEntries[msgId] = entry;

            AppendNewMessageToMessageList(entry);
        }

        private void AppendToContentStreamingEntry(
            string msgId, 
            string delta)
        {
            if (string.IsNullOrEmpty(msgId) || !_contentEntries.TryGetValue(msgId, out var entry))
                return;

            entry.Content += delta;
            entry.ContentLabel.text = entry.Content;
        }
        
        private void FinalizeContentStreamingEntry(
            string msgId
        )
        {
            if (string.IsNullOrEmpty(msgId) || !_contentEntries.TryGetValue(msgId, out var entry))
                return;
            _contentEntries.Remove(msgId);
        }

        private void StartReasoningStreamingEntry(
            string msgId
        )
        {
            var entry = new ChatEntry
            {
                Id = msgId,
                Role = "reasoning",
                Content = string.Empty
            };

            var container = new VisualElement();
            container.AddToClassList(MsgContainerClass);
            container.AddToClassList(MsgAssistantClass);

            // Role label
            var roleLabel = new Label("Reasoning");
            roleLabel.AddToClassList(MsgLabelClass);
            roleLabel.AddToClassList(AssistantLabelClass);
            container.Add(roleLabel);

            // Toggle for show/hide reasoning
            var toggle = new Label(" Hide reasoning");
            toggle.AddToClassList("reasoning-toggle");
            container.Add(toggle);

            // Content label (streaming updates here)
            var content = new Label();
            content.AddToClassList("reasoning-content");
            content.AddToClassList("visible");
            content.text = string.Empty;
            container.Add(content);

            // Toggle click handler
            toggle.RegisterCallback<ClickEvent>(_ =>
            {
                var isVisible = content.ClassListContains("visible");
                if (isVisible)
                {
                    content.RemoveFromClassList("visible");
                    toggle.text = " Show reasoning";
                }
                else
                {
                    content.AddToClassList("visible");
                    toggle.text = " Hide reasoning";
                }
            });

            entry.RootElement = container;
            entry.ContentLabel = content;
            container.userData = entry; // Store reference for future updates
            _reasoningEntries[msgId] = entry;

            AppendNewMessageToMessageList(entry);
        }

        private void AppendToReasoningStreamEntry(
            string msgId,
            string delta
        )
        {
            if (string.IsNullOrEmpty(msgId) || !_reasoningEntries.TryGetValue(msgId, out var entry))
                return;

            entry.Content += delta;
            entry.ContentLabel.text = entry.Content;
        }

        private void FinalizeReasoningStreamingEntry(
            string msgId
        )
        {
            if (string.IsNullOrEmpty(msgId) || !_reasoningEntries.TryGetValue(msgId, out var entry))
                return;
            _reasoningEntries.Remove(msgId);
        }

        private void AddToolCallEntry(string toolCallId, string toolName)
        {
            if (_toolCallEntries.ContainsKey(toolCallId))
                return;

            var entry = new ChatEntry
            {
                Id = toolCallId,
                Role = "tool",
                Content = string.Empty
            };

            var container = new VisualElement();
            container.AddToClassList(MsgContainerClass);
            container.AddToClassList(MsgAssistantClass);
            container.name = $"toolcall-{toolCallId}";

            var header = new Label($"Tool: {toolName}");
            header.AddToClassList("toolcall-header");
            container.Add(header);

            var argsLabel = new Label();
            argsLabel.AddToClassList("toolcall-args");
            argsLabel.text = string.Empty;
            container.Add(argsLabel);

            var resultLabel = new Label();
            resultLabel.AddToClassList("toolcall-result");
            resultLabel.style.display = DisplayStyle.None;
            container.Add(resultLabel);

            entry.RootElement = container;
            entry.ContentLabel = argsLabel;
            container.userData = entry; // Store reference for future updates
            _toolCallEntries[toolCallId] = entry;
            
            AppendNewMessageToMessageList(entry);
        }

        private void AppendToToolCallArgs(string toolCallId, string delta)
        {
            if (!_toolCallEntries.TryGetValue(toolCallId, out var entry) || entry?.ContentLabel == null)
                return;

            entry.Content += delta;
            entry.ContentLabel.text = entry.Content;
        }

        private void SetToolCallResult(string toolCallId, string result)
        {
            if (!_toolCallEntries.TryGetValue(toolCallId, out var entry) || entry?.RootElement == null)
                return;

            var resultLabel = entry.RootElement.Q(className: "toolcall-result") as Label;
            if (resultLabel != null)
            {
                resultLabel.text = $"→ {result}";
                resultLabel.style.display = DisplayStyle.Flex;
            }
        }
        
        private void FinalizeAllStreamingEntries()
        {
            foreach (var msgId in _contentEntries.Keys.ToList())
            {
                FinalizeContentStreamingEntry(msgId);
            }

            foreach (var msgId in _reasoningEntries.Keys.ToList())
            {
                FinalizeReasoningStreamingEntry(msgId);
            }

            foreach (var toolCallId in _toolCallEntries.Keys.ToList())
            {
                _toolCallEntries.Remove(toolCallId);
            }
        }

        private void RemoveStreamingIndicator()
        {
            // The streaming entry itself serves as the indicator
        }
        #endregion
        
        private void AppendNewMessageToMessageList(VisualElement newChildItem)
        {
            var container = _messageList.contentContainer;
            int count = container.childCount;
            if (count > 0)
            {
                // Inserts right before the last active child element
                container.Insert(count - 1, newChildItem);
            }
            else
            {
                container.Add(newChildItem);
            }
        }
        
        private void AppendNewMessageToMessageList(ChatEntry entry)
        {
            AppendNewMessageToMessageList(entry.RootElement);
        }
    }
}
