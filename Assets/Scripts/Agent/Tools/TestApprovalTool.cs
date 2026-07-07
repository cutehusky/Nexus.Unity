using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nexus.Core.Agent;
using Nexus.Core.Tools;

namespace Agent.Tools
{
    /// <summary>
    /// Parameters for the test_approval tool.
    /// Contains a mix of parameter types including nested objects and arrays
    /// to exercise the full schema-driven editable parameter form.
    /// </summary>
    public sealed record MetadataInfo
    {
        /// <summary>
        /// Source of the data.
        /// </summary>
        [ToolParameter("The source or origin of the data.")]
        public string Source { get; init; } = string.Empty;

        /// <summary>
        /// Priority level (1 = low, 5 = critical).
        /// </summary>
        [ToolParameter("Priority level. 1 = low, 5 = critical.")]
        public int Priority { get; init; } = 1;
    }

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

        /// <summary>
        /// Nested metadata object for testing nested object form rendering.
        /// </summary>
        [ToolParameter("Optional metadata including source and priority.")]
        public MetadataInfo Metadata { get; init; }

        /// <summary>
        /// List of tags for testing array form rendering.
        /// </summary>
        [ToolParameter("List of tag strings attached to this message.")]
        public List<string> Tags { get; init; }
    }

    /// <summary>
    /// A test tool designed to exercise the schema-driven tool call approval
    /// and editable parameter form in the chat UI.
    ///
    /// This tool has <see cref="ToolBase{T}.RequiresApproval"/> set to <c>true</c>,
    /// meaning every invocation will pause the agent and show the LLM-generated
    /// parameters in an editable form before execution.
    ///
    /// Parameters include primitives (string, integer, number, boolean),
    /// a nested object (MetadataInfo), and an array (List<string> Tags)
    /// to verify each renders the correct input control.
    /// </summary>
    public sealed class TestApprovalTool : ToolBase<TestApprovalParams>
    {
        public override string Name => "test_approval";
        public override string Description =>
            "A test tool that requires user approval before execution. " +
            "The LLM-generated parameters (message, count, volume, urgent, " +
            "metadata, tags) are displayed to the user for review and editing. " +
            "Use this to test the schema-driven editable parameter form including " +
            "nested objects, arrays, and various input types.";

        public override bool RequiresApproval => true;

        public override Task<ToolResult> ExecuteAsync(
            TestApprovalParams parameters,
            AgentRuntimeData runtimeData,
            string toolCallId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(parameters.Message))
                return Task.FromResult(ToolResult.FromError("Message is required."));

            var count = Math.Max(1, Math.Min(10, parameters.Count));
            var volume = Math.Clamp(parameters.Volume, 0.0, 1.0);

            var result = $"Message: '{parameters.Message}' (x{count})\n" +
                         $"Volume: {volume:F2}\n" +
                         $"Urgent: {(parameters.Urgent ? "Yes" : "No")}\n";

            if (parameters.Metadata != null)
            {
                result += $"Metadata: Source='{parameters.Metadata.Source}', Priority={parameters.Metadata.Priority}\n";
            }

            if (parameters.Tags is { Count: > 0 })
            {
                result += $"Tags: [{string.Join(", ", parameters.Tags)}]\n";
            }

            result += "\nTool executed with approved parameters.";
            return Task.FromResult(ToolResult.FromSuccess(result));
        }
    }
}
