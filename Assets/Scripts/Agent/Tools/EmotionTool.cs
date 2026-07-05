using System.Threading;
using System.Threading.Tasks;
using Nexus.Core.Agent;
using Nexus.Core.Tools;
using UnityEngine;

namespace Agent.Tools
{
    /// <summary>
    /// Parameters for the emotion tool.
    /// The LLM specifies which emotion to apply and at what intensity.
    /// </summary>
    public sealed record EmotionParams : IToolParameter
    {
        /// <summary>
        /// The emotion to display.
        /// Supported values: "neutral", "joy", "angry", "sorrow", "fun"
        /// </summary>
        [ToolParameter("The emotion to display. Supported values: neutral, joy, angry, sorrow, fun")]
        public string Emotion { get; init; } = "neutral";

        /// <summary>
        /// Intensity of the emotion from 0.0 to 1.0.
        /// 0.0 = neutral expression, 1.0 = full expression.
        /// </summary>
        [ToolParameter("Intensity of the emotion from 0.0 to 1.0")]
        public float Intensity { get; init; } = 0.8f;
    }

    /// <summary>
    /// Agent tool that controls the VRM character's facial expressions.
    /// The LLM can call this tool to make the character show emotions.
    /// 
    /// Thread-safe: dispatches Unity API calls to the main thread via
    /// <see cref="MainThreadDispatcher"/>.
    /// </summary>
    public sealed class EmotionTool : ToolBase<EmotionParams>
    {
        public override string Name => "set_emotion";
        public override string Description =>
            "Change the character's facial expression to show a specific emotion. " +
            "Use this when you want to express emotion in response to the user. " +
            "Supported emotions: neutral, joy, angry, sorrow, fun. " +
            "Intensity ranges from 0.0 (neutral) to 1.0 (maximum expression).";

        private readonly VrmController _controller;

        public EmotionTool(VrmController controller)
        {
            _controller = controller;
        }

        public override async Task<ToolResult> ExecuteAsync(
            EmotionParams parameters,
            AgentRuntimeData runtimeData,
            string toolCallId,
            CancellationToken cancellationToken = default)
        {
            if (_controller == null)
            {
                return ToolResult.FromError("VRM character controller is not available.");
            }

            // Validate emotion name
            var emotion = parameters.Emotion?.ToLowerInvariant() ?? "neutral";
            var intensity = Mathf.Clamp01(parameters.Intensity);

            // Dispatch Unity API call to main thread — this tool may be called
            // from a background thread pool thread by the agent framework.
            await MainThreadDispatcher.RunOnMainThread(() =>
            {
                Debug.Log($"[EmotionTool] Setting emotion '{emotion}' with intensity {intensity:F2}.");
                _controller.SetEmotion(emotion, intensity);
            });

            var resultMessage = intensity > 0f
                ? $"Changed character expression to '{emotion}' with intensity {intensity:F2}."
                : $"Reset character expression to neutral.";

            return ToolResult.FromSuccess(resultMessage);
        }
    }
}
