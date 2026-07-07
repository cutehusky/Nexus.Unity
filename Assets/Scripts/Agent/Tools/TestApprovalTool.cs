using System;
using System.Threading;
using System.Threading.Tasks;
using Nexus.Core.Agent;
using Nexus.Core.Tools;

namespace Agent.Tools
{
    /// <summary>
    /// Parameters for the test_approval tool.
    /// Contains a mix of parameter types to exercise the schema-driven editable parameter form.
    /// </summary>
    public sealed record TestApprovalParams : IToolParameter
    {
        /// <summary>
        /// A message to display to the user.
        /// </summary>
        [ToolParameter("The message text to display. Supports plain text only.")]
        public string Message { get; init; } = string.Empty;

        /// <summary>
        /// Number of times to repeat the message.
        /// </summary>
        [ToolParameter("Number of times to repeat the message. Must be between 1 and 10.")]
        public int Count { get; init; } = 1;

        /// <summary>
        /// Volume level from 0.0 to 1.0.
        /// </summary>
        [ToolParameter("Volume level for the message. Range: 0.0 (silent) to 1.0 (maximum).")]
        public double Volume { get; init; } = 0.5;

        /// <summary>
        /// Whether this message is urgent.
        /// </summary>
        [ToolParameter("If true, marks the message as urgent/high-priority.")]
        public bool Urgent { get; init; }
    }

    /// <summary>
    /// A test tool designed to exercise the schema-driven tool call approval
    /// and editable parameter form in the chat UI.
    ///
    /// This tool has <see cref="ToolBase{T}.RequiresApproval"/> set to <c>true</c>,
    /// meaning every invocation will pause the agent and show the LLM-generated
    /// parameters in an editable form before execution.
    ///
    /// The parameters include multiple types (string, integer, number, boolean)
    /// to verify that each renders the correct input control.
    /// </summary>
    public sealed class TestApprovalTool : ToolBase<TestApprovalParams>
    {
        public override string Name => "test_approval";
        public override string Description =>
            "A test tool that requires user approval before execution. " +
            "The LLM-generated parameters (message, count, volume, urgent) are " +
            "displayed to the user for review and editing. " +
            "Use this to test the schema-driven editable parameter form in the UI.";

        /// <summary>
        /// This tool requires explicit user approval.
        /// The <see cref="ToolBase{T}.RequiresApproval"/> is set to <c>true</c>
        /// so that <see cref="ToolBase{T}.ExecuteAsync(string, AgentRuntimeData, string, CancellationToken)"/>
        /// returns a <c>tool_call</c> interrupt with the parameters and schema,
        /// allowing the user to review and edit before execution.
        /// </summary>
        public override bool RequiresApproval => true;

        public override Task<ToolResult> ExecuteAsync(
            TestApprovalParams parameters,
            AgentRuntimeData runtimeData,
            string toolCallId,
            CancellationToken cancellationToken = default)
        {
            // Validate
            if (string.IsNullOrEmpty(parameters.Message))
                return Task.FromResult(ToolResult.FromError("Message is required."));

            var count = Math.Max(1, Math.Min(10, parameters.Count));
            var volume = Math.Clamp(parameters.Volume, 0.0, 1.0);

            var result = $"Message: '{parameters.Message}' (x{count})\n" +
                         $"Volume: {volume:F2}\n" +
                         $"Urgent: {(parameters.Urgent ? "Yes" : "No")}\n\n" +
                         $"Tool executed with approved parameters.";

            return Task.FromResult(ToolResult.FromSuccess(result));
        }
    }
}
