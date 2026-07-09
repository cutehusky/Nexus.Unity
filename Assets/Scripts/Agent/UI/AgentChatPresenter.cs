using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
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
        private readonly List<ResolvedInterrupt> _resolvedInterrupts = new();

        /// <summary>
        /// Current thread ID for the active conversation.
        /// Set by SessionManagerView when loading a past session.
        /// Defaults to a new GUID when starting fresh.
        /// </summary>
        public string CurrentThreadId { get; set; } = Guid.NewGuid().ToString("N");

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

                await StreamAgentRunAsync(CurrentThreadId, runInput);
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

                await StreamAgentRunAsync(CurrentThreadId, runInput);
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
                // Note: Do NOT clear _pendingInterrupts or _resolvedInterrupts here.
                // If the resumed stream received a new interrupt (e.g., LLM retried
                // after a user "Deny"), HandleInterrupt already set them up with the
                // new pending interrupts. Clearing them here would wipe that state,
                // causing OnInterruptResolved to silently return early when the user
                // tries to approve/deny the new interrupt.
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

                case TextMessageContent { Delta: { Length: > 0 } } content:
                    _view.AppendToAssistantEntry(content.MessageId, content.Delta);
                    break;

                case TextMessageEnd end:
                    break;

                case ReasoningMessageStart rStart:
                    _view.StartReasoningEntry(rStart.MessageId);
                    break;

                case ReasoningMessageContent { Delta: { Length: > 0 } } rChunk:
                    _view.AppendToReasoningEntry(rChunk.MessageId, rChunk.Delta);
                    break;

                case ReasoningMessageEnd rEnd:
                    break;

                case ToolCallStart toolStart:
                    _view.AddToolCallEntry(toolStart.ToolCallId, toolStart.ToolCallName);
                    break;

                case ToolCallArgs { Delta: { Length: > 0 } }toolArgs:
                    _view.AppendToToolCallArgs(toolArgs.ToolCallId, toolArgs.Delta);
                    break;
                
                case ToolCallEnd toolEnd:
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
        /// can Approve/Deny. For "tool_call" with a response schema, the user
        /// can review and edit parameters in a dynamic form. For "input_required",
        /// the user can type a value and Submit. Resolved responses are sent back
        /// as <see cref="ResolvedInterrupt"/> when the agent resumes.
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
                    var allowOther = ExtractAllowOtherFromMetadata(interrupt.Metadata);
                    var multiSelect = ExtractMultiSelectFromMetadata(interrupt.Metadata);

                    // Extract response schema for schema-driven editable parameter forms
                    var responseSchema = interrupt.ResponseSchema;

                    // Extract current LLM-generated args from metadata (set by ToolResult.FromToolCallInterrupt)
                    var currentArgs = ExtractCurrentArgs(interrupt.Metadata);

                    var shown = _view.ShowToolCallInterrupt(
                        interrupt.ToolCallId,
                        interrupt.Reason,
                        interrupt.Message ?? string.Empty,
                        options,
                        (approved, input) => OnInterruptResolved(interrupt.Id, approved, input),
                        responseSchema,
                        currentArgs,
                        allowOther,
                        multiSelect);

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
        /// Extracts the allowOther flag from interrupt metadata (set by SelectOptionTool).
        /// </summary>
        private static bool ExtractAllowOtherFromMetadata(IReadOnlyDictionary<string, object> metadata)
        {
            if (metadata == null)
                return false;

            if (metadata.TryGetValue("allowOther", out var allowOtherObj))
            {
                // Handle both bool and string representations
                if (allowOtherObj is bool allowOtherBool)
                    return allowOtherBool;
                if (allowOtherObj is string allowOtherStr)
                    return bool.TryParse(allowOtherStr, out var result) && result;
            }

            return false;
        }

        /// <summary>
        /// Extracts the multiSelect flag from interrupt metadata (set by SelectOptionTool).
        /// </summary>
        private static bool ExtractMultiSelectFromMetadata(IReadOnlyDictionary<string, object> metadata)
        {
            if (metadata == null)
                return false;

            if (metadata.TryGetValue("multiSelect", out var multiSelectObj))
            {
                if (multiSelectObj is bool multiSelectBool)
                    return multiSelectBool;
                if (multiSelectObj is string multiSelectStr)
                    return bool.TryParse(multiSelectStr, out var result) && result;
            }

            return false;
        }

        /// <summary>
        /// Extracts the current LLM-generated tool arguments from interrupt metadata.
        /// The metadata is set by <see cref="ToolResult.FromToolCallInterrupt"/> with key "toolArgs".
        /// Falls back to "funcArgs" for backward compatibility with other interrupt sources.
        /// </summary>
        private static string ExtractCurrentArgs(IReadOnlyDictionary<string, object> metadata)
        {
            if (metadata == null)
                return null;

            // Primary key: "toolArgs" (set by ToolResult.FromToolCallInterrupt in Nexus.Core)
            if (metadata.TryGetValue("toolArgs", out var toolArgsObj) && toolArgsObj is string toolArgsStr)
                return toolArgsStr;

            // Fallback key: "funcArgs" (set by some interrupt sources)
            if (metadata.TryGetValue("funcArgs", out var funcArgsObj) && funcArgsObj is string funcArgsStr)
                return funcArgsStr;

            return null;
        }

        /// <summary>
        /// Called when the user responds to a single interrupt (via approve/deny or input submit).
        /// Only resumes the agent when ALL pending interrupts have been resolved.
        /// Unresolved interrupts are defaulted to Cancelled status.
        ///
        /// For tool_call interrupts with a JSON payload, the payload string is parsed
        /// into a Dictionary so the agent framework can re-serialize it properly
        /// (avoiding double-encoding of JSON strings).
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

            object payload = null;
            if (approved && !string.IsNullOrEmpty(input))
            {
                // For tool_call interrupts with JSON payload (edited parameters),
                // parse the JSON string into a Dictionary to prevent double-encoding
                // when the agent framework calls JsonSerializer.Serialize(Payload).
                var pending = _pendingInterrupts.FirstOrDefault(p => p.Id == interruptId);
                if (pending?.Reason == InterruptReasons.ToolCall)
                {
                    payload = TryParseJsonPayload(input) ?? input;
                }
                else
                {
                    payload = input;
                }
            }

            var resolvedInterrupt = new ResolvedInterrupt
            {
                InterruptId = interruptId,
                Status = approved ? InterruptResolutionStatus.Resolved : InterruptResolutionStatus.Cancelled,
                Payload = payload
            };
            _resolvedInterrupts.Add(resolvedInterrupt);
            if (_resolvedInterrupts.Count < _pendingInterrupts.Count)
            {
                return;
            }

            _ = TryResumeWithInterruptResolutionAsync();
        }

        /// <summary>
        /// Attempts to parse a JSON string into a Dictionary for proper serialization.
        /// Returns null if the input is not a valid JSON object.
        /// </summary>
        private static object TryParseJsonPayload(string input)
        {
            if (string.IsNullOrEmpty(input))
                return null;

            try
            {
                using var doc = JsonDocument.Parse(input);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    // Parse JSON object into a Dictionary for proper re-serialization
                    return JsonSerializer.Deserialize<Dictionary<string, object>>(input);
                }
            }
            catch { /* not JSON, return null to use raw string */ }

            return null;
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
        /// <param name="showNotification">Whether to show a "Session cleared" message (false when loading a saved session).</param>
        public void ClearSession(bool showNotification = true)
        {
            CancelStreaming();
            _cts = new CancellationTokenSource();

            _isProcessing = false;
            _pendingInterrupts = null;
            _resolvedInterrupts.Clear();
            _view.ClearMessages();
            _view.SetProcessing(false);

            if (showNotification)
            {
                _view.AddSystemNotificationMessage("Session cleared. Start a new conversation.");
                _view.ScrollToBottom();
            }
        }

        /// <summary>
        /// Restores a session's messages into the view from the run store.
        /// Called by <see cref="AgentChatManager"/> when the user selects a past session.
        /// </summary>
        public async void RestoreSessionMessagesAsync(string threadId, string? latestRunId = null)
        {
            if (string.IsNullOrEmpty(latestRunId))
                return;

            try
            {
                // Use the agent's shared FileRunStore to get aggregated messages
                var messages = await _agent.RunStore.GetAggregatedMessagesAsync(threadId, latestRunId);

                if (messages.Count == 0)
                {
                    _view.AddSystemNotificationMessage($"Session loaded (no messages).");
                    _view.ScrollToBottom();
                    return;
                }

                foreach (var msg in messages)
                {
                    switch (msg)
                    {
                        case Nexus.Core.Agent.Messages.UserTextMessage userMsg:
                            _view.AddUserMessage(userMsg.Id, userMsg.Content);
                            break;

                        case Nexus.Core.Agent.Messages.AssistantTextMessage assistantMsg:
                            _view.StartAssistantEntry(assistantMsg.Id);
                            _view.AppendToAssistantEntry(assistantMsg.Id, assistantMsg.Content);
                            break;

                        case Nexus.Core.Agent.Messages.ToolTextMessage toolMsg:
                            _view.AddToolCallEntry(toolMsg.ToolCallId, "tool");
                            _view.SetToolCallResult(toolMsg.ToolCallId, toolMsg.Content);
                            break;

                        case Nexus.Core.Agent.Messages.SystemMessage sysMsg:
                            _view.AddSystemNotificationMessage(sysMsg.Content);
                            break;
                    }
                }

                _view.AddSystemNotificationMessage($"Session restored ({messages.Count} messages).");
                _view.ScrollToBottom();
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[AgentChatPresenter] Failed to restore session {threadId}: {ex.Message}");
                _view.AddSystemNotificationMessage($"<color=red>Failed to load session: {ex.Message}</color>");
                _view.ScrollToBottom();
            }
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
