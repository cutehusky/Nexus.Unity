using System;
using System.Collections.Generic;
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
    /// Handles all business logic: sending messages, processing stream events, cancellation,
    /// regeneration, and interrupt resolution (approve/deny/input for tool calls).
    /// This is a plain C# class — it does not depend on Unity lifecycle.
    /// </summary>
    public class AgentChatPresenter : IDisposable
    {
        private readonly Agent _agent;
        private readonly AgentChatView _view;
        private CancellationTokenSource _cts;
        private bool _isProcessing;

        // Interrupt tracking
        private IReadOnlyList<Interrupt> _pendingInterrupts;
        private List<ResolvedInterrupt> _resolvedInterrupts = new List<ResolvedInterrupt>();
        private string _currentThreadId;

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
            _view.SetProcessing(true);

            CancelStreaming();
            _cts = new CancellationTokenSource();

            try
            {
                _currentThreadId = "default-thread";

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

                await StreamAgentRunAsync(_currentThreadId, runInput);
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
                _view.SetProcessing(false);
                _view.ClearStreamingMessages();
                _view.FocusInput();
            }
        }

        /// <summary>
        /// Resumes an interrupted agent run with the user's responses to pending interrupts.
        /// Does NOT add a new user message — only sends the resolved interrupt payloads.
        /// </summary>
        private async Task TryResumeWithInterruptResolutionAsync()
        {
            if (_isProcessing || _pendingInterrupts == null || _resolvedInterrupts.Count == 0)
                return;
            
            if (_resolvedInterrupts.Count != _pendingInterrupts.Count)
            {
                Debug.LogWarning("[AgentChatPresenter] Cannot resume: not all pending interrupts have been resolved.");
                return;
            }
            // check that all resolved interrupts correspond to pending interrupts
            var pendingIds = new HashSet<string>(_pendingInterrupts.Select(i => i.Id));
            var notFound = _resolvedInterrupts.Where(r => !pendingIds.Contains(r.InterruptId)).ToList();
            if (notFound.Count > 0)
            {
                Debug.LogWarning($"[AgentChatPresenter] Cannot resume: resolved interrupts not found in pending interrupts: {string.Join(", ", notFound.Select(r => r.InterruptId))}");
                return;
            }

            _isProcessing = true;
            _view.SetProcessing(true);

            CancelStreaming();
            _cts = new CancellationTokenSource();

            try
            {
                var runInput = new AgentRunInput
                {
                    RunId = Guid.NewGuid().ToString("N"),
                    InputMessages = Array.Empty<UserMessage>(),
                    ResolvedInterrupts = _resolvedInterrupts.ToArray()
                };

                _view.ScrollToBottom();

                await StreamAgentRunAsync(_currentThreadId, runInput);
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
                _pendingInterrupts = null;
                _resolvedInterrupts.Clear();
                _isProcessing = false;
                _view.SetProcessing(false);
                _view.ClearStreamingMessages();
                _view.FocusInput();
            }
        }

        /// <summary>
        /// Shared streaming loop for both initial messages and interrupt resumes.
        /// </summary>
        private async Task StreamAgentRunAsync(string threadId, AgentRunInput runInput)
        {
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

                // ── Interrupt Handling ──
                //
                // Interrupts occur when the agent pauses for human input
                // (e.g., tool-use approval, confirmation, or structured input).
                // The agent emits a RunFinished event with outcome type "interrupt"
                // and a non-empty list of Interrupt items.
                case RunFinished<string> { Outcome: { Type: "interrupt", Interrupts: { Count: > 0 } } } runFinished:
                    HandleInterrupt(runFinished.Outcome.Interrupts);
                    break;
            }

            _view.ScrollToBottom();
        }

        /// <summary>
        /// Handles agent interrupts by displaying interactive controls on the
        /// relevant tool call entries. For "confirmation" interrupts, the user
        /// can Approve/Deny. For "tool_call" / "input_required", the user can
        /// type a value and Submit. Resolved responses are sent back as
        /// <see cref="ResolvedInterrupt"/> when the agent resumes.
        /// </summary>
        private void HandleInterrupt(IReadOnlyList<Interrupt> interrupts)
        {
            _pendingInterrupts = interrupts;
            _resolvedInterrupts.Clear();
            foreach (var interrupt in interrupts)
            {
                // If the interrupt is tied to a tool call, show interactive controls on that entry
                if (!string.IsNullOrEmpty(interrupt.ToolCallId))
                {
                    // Extract options from metadata (for select_option interrupts)
                    var options = ExtractOptionsFromMetadata(interrupt.Metadata);

                    var shown = _view.ShowToolCallInterrupt(
                        interrupt.ToolCallId,
                        interrupt.Reason,
                        interrupt.Message ?? string.Empty,
                        options,
                        (approved, input) => OnInterruptResolved(interrupt.Id, approved, input));

                    if (shown)
                        continue; // skip the generic notification
                }

                // Fallback: show a generic notification for interrupts not tied to a tool call
                var msg = $"  <color=#c8a050>• [{interrupt.Reason}]</color>";
                if (!string.IsNullOrEmpty(interrupt.Message))
                    msg += $" {interrupt.Message}";
                _view.AddSystemNotificationMessage(msg);
            }
        }

        /// <summary>
        /// Extracts the options list from interrupt metadata (set by SelectOptionTool).
        /// </summary>
        private static string[] ExtractOptionsFromMetadata(IReadOnlyDictionary<string, object> metadata)
        {
            if (metadata == null)
                return Array.Empty<string>();

            if (metadata.TryGetValue("options", out var optionsObj) && optionsObj is IEnumerable<object> optionsList)
            {
                return optionsList.Select(o => o?.ToString() ?? string.Empty)
                                  .Where(s => !string.IsNullOrEmpty(s))
                                  .ToArray();
            }

            return Array.Empty<string>();
        }

        /// <summary>
        /// Called when the user responds to a single interrupt (via approve/deny or input submit).
        /// Only resumes the agent when ALL pending interrupts have been resolved.
        /// Unresolved interrupts are defaulted to Cancelled status.
        /// </summary>
        private void OnInterruptResolved(string interruptId, bool approved, string input)
        {
            if (_pendingInterrupts == null) return;

            if (_pendingInterrupts.All(p => p.Id != interruptId))
            {
                Debug.LogWarning($"[AgentChatPresenter] Interrupt {interruptId} not found in pending interrupts.");
                return;
            }

            if (_resolvedInterrupts.Any(r => r.InterruptId == interruptId))
            {
                Debug.LogWarning($"[AgentChatPresenter] Interrupt {interruptId} already resolved.");
                return;
            }
            
            var resolvedInterrupt = new ResolvedInterrupt
            {
                InterruptId = interruptId,
                Status = approved ? InterruptResolutionStatus.Resolved : InterruptResolutionStatus.Cancelled,
                Payload = approved ? input : null
            };
            _resolvedInterrupts.Add(resolvedInterrupt);
            if (_resolvedInterrupts.Count < _pendingInterrupts.Count)
            {
                return;
            }

            _ = TryResumeWithInterruptResolutionAsync();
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
            _pendingInterrupts = null;
            _resolvedInterrupts.Clear();
            _view.ClearMessages();
            _view.SetProcessing(false);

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
