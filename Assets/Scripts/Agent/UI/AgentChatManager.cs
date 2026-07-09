using System.IO;
using System.Linq;
using Agent.UI.Models;
using UnityEngine;
using UnityEngine.UIElements;

namespace Agent.UI
{
    /// <summary>
    /// Entry-point MonoBehaviour for the MVP-style chat UI.
    /// Owns the AgentChatView (View), AgentChatPresenter (Presenter),
    /// and SessionManagerView for browsing past conversations.
    /// Wires them to the Agent (Model) and FileRunStore data.
    ///
    /// Inspector Setup:
    /// 1. Attach this to the same GameObject as UIDocument
    /// 2. Assign Agent reference (or leave empty to auto-find)
    /// 3. Reference AgentChatWindow.uxml as the UIDocument's source
    /// </summary>
    public class AgentChatManager : MonoBehaviour
    {
        [Header("UIDocument Reference")]
        [SerializeField] private UIDocument uiDocument;

        [Header("Agent References")]
        [SerializeField] private Agent agent;

        [Header("Settings")]
        [SerializeField] private bool autoScrollToBottom = true;

        // MVP components
        private AgentChatView _view;
        private AgentChatPresenter _presenter;
        private SessionManagerView _sessionManager;

        private void Awake()
        {
            if (uiDocument == null)
                uiDocument = GetComponent<UIDocument>();

            if (agent == null)
                agent = FindFirstObjectByType<Agent>();
        }

        private void OnEnable()
        {
            if (agent == null)
            {
                Debug.LogError("[AgentChatManager] Agent reference not found. Assign in Inspector.");
                return;
            }

            if (uiDocument == null)
            {
                Debug.LogError("[AgentChatManager] UIDocument not found. Assign in Inspector.");
                return;
            }

            var root = uiDocument.rootVisualElement;

            // Create Session Manager dialog using the agent's shared FileRunStore
            _sessionManager = new SessionManagerView(root, agent.RunStore);
            _sessionManager.SessionSelected += OnSessionSelected;
            _sessionManager.NewSessionRequested += OnNewSessionRequested;
            _sessionManager.SessionDeleted += OnSessionDeleted;
            _sessionManager.Refresh();

            // Add a "Sessions" button to the topbar
            var topbar = root.Q<VisualElement>("ChatTopBar");
            if (topbar != null)
            {
                var sessionsBtn = new Button { text = "Sessions" };
                sessionsBtn.AddToClassList("ds-btn");
                sessionsBtn.AddToClassList("ds-btn--ghost");
                sessionsBtn.AddToClassList("ds-btn--sm");
                sessionsBtn.AddToClassList("sessions-toggle-btn");
                sessionsBtn.clicked += () => _sessionManager.Open();
                topbar.Add(sessionsBtn);
            }

            // Create View and Presenter
            _view = new AgentChatView(this, autoScrollToBottom);
            _presenter = new AgentChatPresenter(agent, _view);

            // Initialize the view (queries UXML elements, wires UI events)
            _view.Initialize(uiDocument);

            // Show welcome message
            _presenter.ShowWelcome();
        }

        private void OnDisable()
        {
            _sessionManager = null;

            // Clean up
            _presenter?.Dispose();
            _presenter = null;

            _view?.Shutdown();
            _view = null;
        }

        // ── Session Event Handlers ──

        private void OnSessionSelected(SessionInfo session)
        {
            Debug.Log($"[AgentChatManager] Loading session: {session.ThreadId} ({session.DisplayName})");

            // Clear the current view and presenter state
            _presenter?.ClearSession(false);

            // Set the thread ID so new messages continue this session
            if (_presenter != null)
                _presenter.CurrentThreadId = session.ThreadId;

            // Restore messages from the agent's shared run store
            _presenter?.RestoreSessionMessagesAsync(session.ThreadId, session.LatestRunId);

            // Refresh session list (current session now appears)
            _sessionManager?.Refresh();
        }

        private void OnNewSessionRequested()
        {
            Debug.Log("[AgentChatManager] Starting new session");
            _presenter?.ClearSession();
            _sessionManager?.Refresh();
        }

        private void OnSessionDeleted(SessionInfo session)
        {
            Debug.Log($"[AgentChatManager] Deleting session: {session.ThreadId}");

            try
            {
                var threadDir = System.IO.Path.Combine(agent.RunStore.DataDirectory, session.ThreadId);
                if (Directory.Exists(threadDir))
                    Directory.Delete(threadDir, recursive: true);
                _sessionManager?.Refresh();
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[AgentChatManager] Failed to delete session {session.ThreadId}: {ex.Message}");
            }
        }

        #region Public API (delegated to Presenter)

        /// <summary>
        /// Clears all messages and starts a fresh session.
        /// </summary>
        public void ClearSession()
        {
            _presenter?.ClearSession();
            _sessionManager?.Refresh();
        }

        /// <summary>
        /// Cancels the current streaming response.
        /// </summary>
        public void CancelStreaming()
        {
            _presenter?.CancelStreaming();
        }

        #endregion
    }
}
