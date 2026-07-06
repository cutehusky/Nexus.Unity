using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UIElements;

namespace Agent.UI
{
    /// <summary>
    /// Entry-point MonoBehaviour for the MVP-style chat UI.
    /// Owns the AgentChatView (View) and AgentChatPresenter (Presenter),
    /// and wires them to the Agent (Model).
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

            // Create View and Presenter
            _view = new AgentChatView(autoScrollToBottom);
            _presenter = new AgentChatPresenter(agent, _view);

            // Initialize the view (queries UXML elements, wires UI events)
            _view.Initialize(uiDocument);

            // Show welcome message
            _presenter.ShowWelcome();
        }

        private void OnDisable()
        {
            // Clean up
            _presenter?.Dispose();
            _presenter = null;

            _view?.Shutdown();
            _view = null;
        }

        #region Public API (delegated to Presenter)

        /// <summary>
        /// Clears all messages and starts a fresh session.
        /// </summary>
        public void ClearSession()
        {
            _presenter?.ClearSession();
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
