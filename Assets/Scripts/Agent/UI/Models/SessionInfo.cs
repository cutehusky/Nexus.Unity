using System;

namespace Agent.UI.Models
{
    /// <summary>
    /// Represents a saved conversation session (thread) from the FileRunStore.
    /// Pure data model — no VisualElement references.
    /// </summary>
    public class SessionInfo
    {
        /// <summary>Unique thread identifier (folder name in the run store).</summary>
        public string ThreadId { get; set; } = string.Empty;

        /// <summary>Display-friendly name for the session (derived from first user message or threadId).</summary>
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>Timestamp of the last activity in this session.</summary>
        public DateTime LastActivity { get; set; } = DateTime.MinValue;

        /// <summary>Number of messages in the session.</summary>
        public int MessageCount { get; set; }

        /// <summary>The latest run ID in this thread (for resuming).</summary>
        public string? LatestRunId { get; set; }
    }
}
