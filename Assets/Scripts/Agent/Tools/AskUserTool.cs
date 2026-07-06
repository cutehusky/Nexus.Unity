using System;
using System.Threading;
using System.Threading.Tasks;
using Nexus.Core.Agent;
using Nexus.Core.Tools;

namespace Agent.Tools
{
    /// <summary>
    /// Parameters for the ask_user tool.
    /// The LLM specifies the question to ask the user.
    /// </summary>
    public sealed record AskUserParams : IToolParameter
    {
        /// <summary>
        /// The question to ask the user.
        /// </summary>
        [ToolParameter("The question to ask the user")]
        public string Question { get; init; } = string.Empty;

        /// <summary>
        /// Optional placeholder text for the input field.
        /// </summary>
        [ToolParameter("Optional placeholder text for the input field")]
        public string? Placeholder { get; init; }
    }

    /// <summary>
    /// Tool that asks the user a question and waits for their text input.
    /// The agent pauses until the user types a response in the chat UI,
    /// then the response is injected back as the tool result.
    /// </summary>
    public sealed class AskUserTool : ToolBase<AskUserParams>
    {
        public override string Name => "ask_user";
        public override string Description =>
            "Ask the user a question and wait for their text input. " +
            "Use this when you need information from the user to proceed. " +
            "The user will see a text input field where they can type their answer.";

        public override async Task<ToolResult> ExecuteAsync(
            AskUserParams parameters,
            AgentRuntimeData runtimeData,
            string toolCallId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(parameters.Question))
                return ToolResult.FromError("Question is required.");

            // Create an input-required interrupt tied to this tool call
            var interrupt = new Interrupt
            {
                Id = Guid.NewGuid().ToString("N"),
                Reason = InterruptReasons.InputRequired,
                Message = parameters.Question,
                ToolCallId = toolCallId,
                AssistantMessageId = runtimeData.ToolCallsInThisIteration.Count > 0
                    ? runtimeData.ToolCallsInThisIteration[0].MessageId
                    : string.Empty
            };

            return await Task.FromResult(ToolResult.FromInterrupt(interrupt)).ConfigureAwait(false);
        }
    }
}
