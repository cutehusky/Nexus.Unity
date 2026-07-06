using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nexus.Core.Agent;
using Nexus.Core.Agent.Event;
using Nexus.Core.Agent.Messages;
using UnityEngine;

namespace Agent.UI
{
    /// <summary>
    /// Presenter component in the MVP architecture.
    /// Orchestrates communication between the Model (Agent) and the View (AgentChatView).
    /// Handles all business logic: sending messages, processing stream events, cancellation, regeneration.
    /// This is a plain C# class — it does not depend on Unity lifecycle.
    /// </summary>
    public class AgentChatPresenter : IDisposable
    {
        private readonly Agent _agent;
        private readonly AgentChatView _view;
        private CancellationTokenSource _cts;
        private bool _isProcessing;

        public AgentChatPresenter(Agent agent, AgentChatView view)
        {
            _agent = agent ?? throw new ArgumentNullException(nameof(agent));
            _view = view ?? throw new ArgumentNullException(nameof(view));

            // Subscribe to view events
            _view.SendRequested += OnSendRequested;
            _view.RegenerateRequested += OnRegenerateRequestedAsync;
            _view.CancelRequested += OnCancelRequested;
            _view.ClearSessionRequested += OnClearSessionRequested;
        }

        /// <summary>
        /// Shows the welcome message with agent info.
        /// Called once after the view is fully initialized.
        /// </summary>
        public void ShowWelcome()
        {
            var msg = "Welcome! Type a message to begin.";
            msg += $"\nAgent: {_agent.AgentName} ({_agent.AgentId}), Model: {_agent.Model}";
            msg += "\nTool: \n";
            msg = _agent.Tools.Aggregate(msg, (current, tool) => current + $"- {tool.Name}: {tool.Description}\n");
            _view.AddSystemNotificationMessage(msg);
            _view.ScrollToBottom();
        }

        // ── Event Handlers ──

        private void OnSendRequested(string message)
        {
            if (_isProcessing) return;
            _ = SendMessageToAgentAsync(message);
        }

        private async void OnRegenerateRequestedAsync(string msgId, string messageContent)
        {
            if (_isProcessing) return;

            // Remove all messages after the user message from the view
            _view.RemoveMessagesAfterUserMessage(msgId);

            // Re-send the user's original message to the agent
            await SendMessageToAgentAsync(messageContent);
        }

        private void OnCancelRequested()
        {
            _cts?.Cancel();
        }

        private void OnClearSessionRequested()
        {
            ClearSession();
        }

        // ── Core Business Logic ──

        private async Task SendMessageToAgentAsync(string message, string parentMessageId = null)
        {
            if (_isProcessing)
                return;
            
            _view.ClearStreamingMessages();
            if (_agent == null)
            {
                _view.AddErrorMessage("Agent component not found.");
                _view.ScrollToBottom();
                return;
            }

            _isProcessing = true;
            // _view.SetProcessing(true);

            CancelStreaming();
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
                    ParentRunId = parentMessageId,
                    InputMessages = new[] { userMessage }
                };

                // Add user message to UI
                _view.AddUserMessage(userMessage.Id, userMessage.Content);
                _view.ScrollToBottom();

                var eventStream = _agent.StreamAgentEventsAsync(threadId, runInput, _cts.Token);
                if (eventStream == null)
                {
                    _view.AddSystemNotificationMessage("\n[Agent not initialized.]");
                    _view.ScrollToBottom();
                    return;
                }

                await foreach (var evt in eventStream)
                {
                    HandleStreamEvent(evt);
                }
            }
            catch (OperationCanceledException)
            {
                _view.AddSystemNotificationMessage("\n(Cancelled)");
                _view.ScrollToBottom();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AgentChatPresenter] Error: {ex.Message}");
                _view.AddSystemNotificationMessage($"\n<color=red>Error: {ex.Message}</color>");
                _view.ScrollToBottom();
            }
            finally
            {
                _isProcessing = false;
                // _view.SetProcessing(false);
                _view.ClearStreamingMessages();
                _view.FocusInput();
            }
        }

        // ── Stream Event Processing ──

        private void HandleStreamEvent(IEvent evt)
        {
            switch (evt)
            {
                case TextMessageStart start:
                    _view.StartAssistantEntry(start.MessageId);
                    break;

                case TextMessageContent content:
                    _view.AppendToAssistantEntry(content.MessageId, content.Delta);
                    break;

                case TextMessageChunk { Delta: { Length: > 0 } } chunk:
                    _view.AppendToAssistantEntry(chunk.MessageId, chunk.Delta);
                    break;

                case TextMessageEnd end:
                    break;

                case ReasoningMessageStart rStart:
                    _view.StartReasoningEntry(rStart.MessageId);
                    break;

                case ReasoningMessageChunk { Delta: { Length: > 0 } } rChunk:
                    _view.AppendToReasoningEntry(rChunk.MessageId, rChunk.Delta);
                    break;

                case ReasoningMessageEnd rEnd:
                    break;

                case ToolCallStart toolStart:
                    _view.AddToolCallEntry(toolStart.ToolCallId, toolStart.ToolCallName);
                    break;

                case ToolCallArgs toolArgs:
                    _view.AppendToToolCallArgs(toolArgs.ToolCallId, toolArgs.Delta);
                    break;

                case ToolCallResult toolResult:
                    _view.SetToolCallResult(toolResult.ToolCallId, toolResult.Content);
                    break;

                case RunError error:
                    _view.AddSystemNotificationMessage($"<color=red>Error: {error.Message}</color>");
                    break;

                case StepStarted step:
                    Debug.Log($"[AgentChat] Step {step.StepName}");
                    break;
            }

            _view.ScrollToBottom();
        }

        // ── Public API ──

        /// <summary>
        /// Cancels the current streaming response.
        /// </summary>
        public void CancelStreaming()
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }

        /// <summary>
        /// Clears the session and resets state.
        /// </summary>
        public void ClearSession()
        {
            CancelStreaming();
            _cts = new CancellationTokenSource();

            _isProcessing = false;
            _view.ClearMessages();
            // _view.SetProcessing(false);

            _view.AddSystemNotificationMessage("Session cleared. Start a new conversation.");
            _view.ScrollToBottom();
        }

        /// <summary>
        /// Cleans up event subscriptions when the presenter is no longer needed.
        /// </summary>
        public void Dispose()
        {
            _view.SendRequested -= OnSendRequested;
            _view.RegenerateRequested -= OnRegenerateRequestedAsync;
            _view.CancelRequested -= OnCancelRequested;
            _view.ClearSessionRequested -= OnClearSessionRequested;

            CancelStreaming();
        }
    }
}
