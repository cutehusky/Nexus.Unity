using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Agent.UI.Models;
using UnityEngine;
using UnityEngine.UIElements;

namespace Agent.UI
{
    /// <summary>
    /// Dialog view for browsing and managing saved conversation sessions
    /// persisted by the <see cref="FileRunStore"/>.
    ///
    /// Scans the run store's data directory for thread folders and their latest run files,
    /// displaying each as a clickable session card in a modal overlay dialog.
    /// </summary>
    public class SessionManagerView
    {
        // ── Events ──
        public event Action<SessionInfo> SessionSelected;
        public event Action<SessionInfo> SessionDeleted;
        public event Action NewSessionRequested;
        public event Action DialogClosed;

        private readonly FileRunStore _store;
        private readonly VisualElement _root;

        // Dialog elements
        private readonly VisualElement _overlay;
        private readonly VisualElement _dialog;
        private readonly VisualElement _sessionList;
        private readonly Label _emptyLabel;
        private readonly Label _headerLabel;

        private List<SessionInfo> _sessions = new();

        /// <summary>
        /// Initializes the session manager dialog.
        /// The dialog is added to the root element and hidden by default.
        /// </summary>
        /// <param name="root">The root VisualElement (used to attach the overlay).</param>
        /// <param name="store">The FileRunStore instance for session data access.</param>
        public SessionManagerView(VisualElement root, FileRunStore store)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _store = store ?? throw new ArgumentNullException(nameof(store));

            // ── Overlay (full-screen backdrop) ──
            _overlay = new VisualElement();
            _overlay.AddToClassList("session-overlay");
            _overlay.style.display = DisplayStyle.None;

            // Click backdrop to close
            _overlay.RegisterCallback<ClickEvent>(evt =>
            {
                // Only close if the overlay itself (not a child dialog element) was clicked
                if (evt.target == _overlay)
                    Close();
            });

            // ── Dialog panel ──
            _dialog = new VisualElement();
            _dialog.AddToClassList("session-dialog");
            _overlay.Add(_dialog);

            // Header row
            var header = new VisualElement();
            header.AddToClassList("session-dialog-header");

            _headerLabel = new Label("Sessions");
            _headerLabel.AddToClassList("session-dialog-title");
            header.Add(_headerLabel);

            var closeBtn = new Button { text = "✕" };
            closeBtn.AddToClassList("ds-btn");
            closeBtn.AddToClassList("ds-btn--ghost");
            closeBtn.AddToClassList("ds-btn--sm");
            closeBtn.AddToClassList("session-dialog-close");
            closeBtn.clicked += Close;
            header.Add(closeBtn);

            _dialog.Add(header);

            // Action buttons row
            var actionRow = new VisualElement();
            actionRow.AddToClassList("session-dialog-actions");

            var newBtn = new Button { text = "+ New Session" };
            newBtn.AddToClassList("ds-btn");
            newBtn.AddToClassList("ds-btn--primary");
            newBtn.AddToClassList("session-dialog-new-btn");
            newBtn.clicked += () =>
            {
                NewSessionRequested?.Invoke();
                Close();
            };
            actionRow.Add(newBtn);

            var refreshBtn = new Button { text = "↻ Refresh" };
            refreshBtn.AddToClassList("ds-btn");
            refreshBtn.AddToClassList("ds-btn--ghost");
            refreshBtn.AddToClassList("session-dialog-refresh-btn");
            refreshBtn.clicked += Refresh;
            actionRow.Add(refreshBtn);

            _dialog.Add(actionRow);

            // Session list scroll view
            var scrollView = new ScrollView();
            scrollView.AddToClassList("session-dialog-scroll");
            _dialog.Add(scrollView);

            _sessionList = scrollView.contentContainer;
            _sessionList.AddToClassList("session-dialog-list");

            // Empty state
            _emptyLabel = new Label("No saved sessions.\nStart a conversation to create one.");
            _emptyLabel.AddToClassList("session-dialog-empty");
            _sessionList.Add(_emptyLabel);

            // Attach to root
            _root.Add(_overlay);
        }

        /// <summary>
        /// Opens the session manager dialog and refreshes the session list.
        /// </summary>
        public void Open()
        {
            Refresh();
            _overlay.style.display = DisplayStyle.Flex;
        }

        /// <summary>
        /// Closes the session manager dialog.
        /// </summary>
        public void Close()
        {
            _overlay.style.display = DisplayStyle.None;
            DialogClosed?.Invoke();
        }

        /// <summary>
        /// Scans the data directory and refreshes the session list.
        /// </summary>
        public void Refresh()
        {
            _sessions = ScanSessions();
            Render();
        }

        /// <summary>
        /// Returns the list of currently loaded sessions.
        /// </summary>
        public IReadOnlyList<SessionInfo> Sessions => _sessions.AsReadOnly();

        // ── Session Scanning ──

        private List<SessionInfo> ScanSessions()
        {
            try
            {
                var result = _store.GetSessionsAsync().GetAwaiter().GetResult();
                return result.ToList();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SessionManager] Failed to scan sessions: {ex.Message}");
                return new List<SessionInfo>();
            }
        }

        private static string DeriveDisplayName(string threadId, string? firstUserMessage)
        {
            if (!string.IsNullOrEmpty(firstUserMessage))
            {
                var text = firstUserMessage.Replace("\r", "").Replace("\n", " ").Trim();
                return text.Length > 60 ? text[..60] + "..." : text;
            }

            return threadId.Length > 16 ? threadId[..16] + "..." : threadId;
        }

        // ── Rendering ──

        private void Render()
        {
            _sessionList.Clear();

            if (_sessions.Count == 0)
            {
                _sessionList.Add(_emptyLabel);
                _headerLabel.text = "Sessions";
                return;
            }

            _headerLabel.text = $"Sessions ({_sessions.Count})";

            foreach (var session in _sessions)
            {
                var card = BuildSessionCard(session);
                _sessionList.Add(card);
            }
        }

        private VisualElement BuildSessionCard(SessionInfo session)
        {
            var card = new VisualElement();
            card.AddToClassList("session-dialog-card");
            card.userData = session;

            card.RegisterCallback<ClickEvent>(_ =>
            {
                SessionSelected?.Invoke(session);
                Close();
            });

            var nameLabel = new Label(session.DisplayName);
            nameLabel.AddToClassList("session-dialog-card-name");
            card.Add(nameLabel);

            var metaRow = new VisualElement();
            metaRow.AddToClassList("session-dialog-card-meta");

            var timeLabel = new Label(FormatTimestamp(session.LastActivity));
            timeLabel.AddToClassList("session-dialog-card-time");
            metaRow.Add(timeLabel);

            var countLabel = new Label($"{session.MessageCount} msgs");
            countLabel.AddToClassList("session-dialog-card-count");
            metaRow.Add(countLabel);

            card.Add(metaRow);

            var deleteBtn = new Button { text = "✕" };
            deleteBtn.AddToClassList("ds-btn");
            deleteBtn.AddToClassList("ds-btn--danger");
            deleteBtn.AddToClassList("ds-btn--sm");
            deleteBtn.AddToClassList("session-dialog-card-delete");
            deleteBtn.RegisterCallback<ClickEvent>(evt =>
            {
                evt.StopPropagation();
                SessionDeleted?.Invoke(session);
            });
            card.Add(deleteBtn);

            return card;
        }

        private static string FormatTimestamp(DateTime dt)
        {
            if (dt == DateTime.MinValue) return "unknown";

            var diff = DateTime.UtcNow - dt.ToUniversalTime();

            if (diff.TotalMinutes < 1) return "just now";
            if (diff.TotalHours < 1) return $"{(int)diff.TotalMinutes}m ago";
            if (diff.TotalDays < 1) return $"{(int)diff.TotalHours}h ago";
            if (diff.TotalDays < 7) return $"{(int)diff.TotalDays}d ago";

            return dt.ToLocalTime().ToString("MMM dd, HH:mm");
        }
    }
}
