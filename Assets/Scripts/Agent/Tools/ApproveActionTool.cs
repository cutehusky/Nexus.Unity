using System;
using System.Threading;
using System.Threading.Tasks;
using Nexus.Core.Agent;
using Nexus.Core.Tools;

namespace Agent.Tools
{
    /// <summary>
    /// Parameters for the approve_action tool.
    /// The LLM specifies the action description that needs user approval.
    /// </summary>
    public sealed record ApproveActionParams : IToolParameter
    {
        /// <summary>
        /// Description of the action that requires approval.
        /// Shown to the user in the Approve/Deny prompt.
        /// </summary>
        [ToolParameter("Description of the action that requires user approval")]
        public string Action { get; init; } = string.Empty;

        /// <summary>
        /// Optional reason explaining why approval is needed.
        /// </summary>
        [ToolParameter("Optional reason explaining why approval is needed")]
        public string? Reason { get; init; }
    }

    /// <summary>
    /// Tool that triggers a confirmation interrupt, requiring the user
    /// to approve or deny before the action proceeds.
    /// The agent pauses until the user responds via the chat UI,
    /// then the result ("approved" or "denied") is injected back.
    /// </summary>
    public sealed class ApproveActionTool : ToolBase<ApproveActionParams>
    {
        public override string Name => "approve_action";
        public override string Description =>
            "Ask the user to approve or deny an action before executing it. " +
            "Use this for potentially significant operations that need human confirmation. " +
            "Provide a clear description of what action needs approval. " +
            "The user will see Approve/Deny buttons in the chat.";

        public override async Task<ToolResult> ExecuteAsync(
            ApproveActionParams parameters,
            AgentRuntimeData runtimeData,
            string toolCallId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(parameters.Action))
                return ToolResult.FromError("Action description is required.");

            var message = parameters.Action;
            if (!string.IsNullOrEmpty(parameters.Reason))
                message += $"\nReason: {parameters.Reason}";

            // Create a confirmation interrupt tied to this tool call
            var interrupt = new Interrupt
            {
                Id = Guid.NewGuid().ToString("N"),
                Reason = InterruptReasons.Confirmation,
                Message = message,
                ToolCallId = toolCallId,
                AssistantMessageId = runtimeData.ToolCallsInThisIteration.Count > 0
                    ? runtimeData.ToolCallsInThisIteration[0].MessageId
                    : string.Empty
            };
            
            return await Task.FromResult(ToolResult.FromInterrupt(interrupt));
        }
    }
}
