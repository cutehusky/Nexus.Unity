using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nexus.Core.Agent;
using Nexus.Core.Tools;

namespace Agent.Tools
{
    /// <summary>
    /// Parameters for the select_option tool.
    /// The LLM specifies the question/prompt and the available options.
    /// </summary>
    public sealed record SelectOptionParams : IToolParameter
    {
        /// <summary>
        /// The question or prompt for the user.
        /// </summary>
        [ToolParameter("The question or prompt for the user")]
        public string Prompt { get; init; } = string.Empty;

        /// <summary>
        /// Comma-separated list of options for the user to choose from.
        /// Each option should be a single word or short phrase.
        /// Example: "option1,option2,option3"
        /// </summary>
        [ToolParameter("Comma-separated list of options for the user to choose from")]
        public string Options { get; init; } = string.Empty;
    }

    /// <summary>
    /// Tool that presents the user with a list of options to choose from.
    /// The agent pauses until the user selects an option via the chat UI,
    /// then the selected option is injected back as the tool result.
    /// </summary>
    public sealed class SelectOptionTool : ToolBase<SelectOptionParams>
    {
        public override string Name => "select_option";
        public override string Description =>
            "Present the user with a list of options to choose from. " +
            "Use this when the user needs to make a selection from predefined choices. " +
            "Provide a clear prompt and comma-separated options. " +
            "The user will see the options and can select one.";

        public override async Task<ToolResult> ExecuteAsync(
            SelectOptionParams parameters,
            AgentRuntimeData runtimeData,
            string toolCallId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(parameters.Prompt))
                return ToolResult.FromError("Prompt is required.");

            if (string.IsNullOrEmpty(parameters.Options))
                return ToolResult.FromError("Options list is required.");

            var optionsList = parameters.Options
                .Split(',')
                .Select(o => o.Trim())
                .Where(o => !string.IsNullOrEmpty(o))
                .ToList();

            if (optionsList.Count == 0)
                return ToolResult.FromError("At least one valid option is required.");

            // Format the message with the prompt and available options
            var message = $"{parameters.Prompt}\n\nOptions:\n" +
                          string.Join("\n", optionsList.Select((o, i) => $"  {i + 1}. {o}"));

            // Create a tool_call interrupt tied to this tool call
            var interrupt = new Interrupt
            {
                Id = Guid.NewGuid().ToString("N"),
                Reason = "select_option",
                Message = message,
                ToolCallId = toolCallId,
                AssistantMessageId = runtimeData.ToolCallsInThisIteration.Count > 0
                    ? runtimeData.ToolCallsInThisIteration[0].MessageId
                    : string.Empty,
                Metadata = new Dictionary<string, object>
                {
                    ["options"] = optionsList,
                    ["prompt"] = parameters.Prompt
                }
            };
            
            return await Task.FromResult(ToolResult.FromInterrupt(interrupt));
        }
    }
}
