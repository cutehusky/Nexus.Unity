using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using Nexus.Core.Agent;
using Nexus.Core.Agent.Context;
using Nexus.Core.Agent.Event;
using Nexus.Core.LLM;
using Nexus.Core.ReAct;
using Nexus.Core.Tools;
using Nexus.Core.Logger;
using Nexus.Core.Tools.BuiltIn;
using Nexus.OpenAI;
using UnityEngine;

namespace Agent
{
    /// <summary>
    /// Main startup / entry-point for the VRM agent demo.
    /// Initializes the AI agent with tools and provides
    /// a streaming interface for the UI to consume.
    /// 
    /// Inspector Setup:
    /// 1. Attach this to a GameObject in the scene
    /// 2. Assign VrmAgentController reference (the VRM character)
    /// 3. Set your OpenAI API key and endpoint
    /// 4. The AgentUIController will call ProcessUserMessageAsync
    /// </summary>
    public class Agent : MonoBehaviour
    {
        [Header("LLM Configuration")]
        [SerializeField] private string endpoint = "https://api.deepseek.com";
        [SerializeField] private string model = "deepseek-v4-flash";
        [SerializeField] private int maxTokens = 4096;
        [SerializeField][Range(0f, 2f)] private double temperature = 0.7;

        [Header("Agent Configuration")]
        [SerializeField] private string agentId = "vrm-agent";
        [SerializeField] private string agentName = "VRM Assistant";
        [SerializeField] private int maxIterations = 10;

        [Header("Run Store")]
        [SerializeField] private string runDataDir = "data/runs";

        [Header("Character Reference")]
        [SerializeField] private VrmController vrmController;

        [Header("System Prompt")]
        [TextArea(3, 10)]
        [SerializeField] private string systemPrompt =
            "You are a friendly AI assistant embodied in a 3D VRM character. " +
            "You have access to facial expressions to convey emotion.\n\n" +
            "Rules:\n" +
            "- Be conversational, concise, and helpful.\n" +
            "- Use the set_emotion tool to express emotions that match the conversation tone.\n" +
            "  For example: use 'joy' when happy, 'sorrow' when sympathetic, 'angry' when frustrated, " +
            "'fun' when being playful, 'neutral' for calm responses.\n" +
            "- Keep responses brief (1-3 sentences typically).\n" +
            "- You can also use 'fun' for light-hearted or joking responses.\n" +
            "- You have access to a test_approval tool for testing parameter approval. " +
            "When asked, use test_approval with a message, count, volume, and urgent flag.";
        private string _apiKey;

        // Agent instance
        private ReActAgent<string> _agent;
        private ILlmProvider _llmProvider;
        private ToolCollection _toolCollection;
        private FileLogger _logger;
        private FileRunStore _runStore;
        
        public ReActAgent<string> AgentInstance => _agent;
        public string AgentId => agentId;
        public string AgentName => agentName;
        public string Model => model;
        public string RunDataDir => runDataDir;
        public FileRunStore RunStore => _runStore;
        public ToolCollection Tools => _toolCollection;
        

        private void OnDestroy()
        {
            _logger?.Dispose();
            _logger = null;
        }

        private void Awake()
        {
            if (vrmController == null)
                vrmController = FindFirstObjectByType<VrmController>();
            try
            {
                InitializeAgent();
                Debug.Log("[Startup] Agent initialized successfully.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Startup] Failed to initialize agent: {ex.Message}");
            }
        }

        /// <summary>
        /// Streams raw agent events for a user message.
        /// Used by the UI Toolkit chat manager for structured display.
        /// Returns null if the agent is not initialized.
        /// </summary>
        public IAsyncEnumerable<IEvent> StreamAgentEventsAsync(
            string threadId,
            AgentRunInput runInput,
            CancellationToken cancellationToken = default)
        {
            return _agent?.StreamAsync(threadId, runInput, cancellationToken);
        }

      

        #region Initialization

        private void InitializeAgent()
        {
            LoadEnvFile();
            _apiKey = _env.GetValueOrDefault("OPENAI_API_KEY");
            
            try
            {
                // ── LLM Provider ──
                if (string.IsNullOrEmpty(_apiKey) || _apiKey == "your-api-key-here")
                {
                    Debug.LogWarning("[Startup] OpenAI API key not configured. Agent will not function.");
                    return;
                }

                // ── File Logger ──
                var logPath = System.IO.Path.Combine(Application.persistentDataPath, "Logs", $"{agentId}_{DateTime.Now:yyyyMMdd_HHmmss}.log");
                _logger = new FileLogger(logPath, append: false);
                Debug.Log($"[Startup] Agent logging to: {logPath}");

                _llmProvider = new OpenAiLlmProvider(
                    _apiKey,
                    new Uri(endpoint),
                    model,
                    logger: _logger
                    );

                // ── Model Configuration ──
                var modelConfig = new ModelConfig
                {
                    Model = model,
                    MaxTokens = maxTokens,
                    Temperature = temperature,
                };

                // ── Register Tools ──
                _toolCollection = new ToolCollection();

                if (vrmController != null)
                {
                    _toolCollection.Register(new Tools.EmotionTool(vrmController));

                    // Debug: log the auto-generated tool schema to verify reflection works
                    var toolDefs = _toolCollection.ToToolDefinitions();
                    foreach (var def in toolDefs)
                    {
                        var schemaJson = JsonSerializer.Serialize(def.Parameters, new JsonSerializerOptions { WriteIndented = true });
                        Debug.Log($"[Startup] Tool '{def.Name}' schema:\n{schemaJson}");
                    }
                }
                else
                {
                    Debug.LogWarning("[Startup] VrmAgentController not assigned. EmotionTool not registered.");
                }

                // ── Register Interrupt/Input Tools ──
                _toolCollection.Register(new UserConfirmTool());
                _toolCollection.Register(new AskUserTool());
                _toolCollection.Register(new SelectOptionTool());

                // ── Register Test Approval Tool (RequiresApproval = true) ──
                // This tool demonstrates the schema-driven editable parameter form.
                // When called, the agent pauses and shows the LLM-generated parameters
                // (message, count, volume, urgent) in editable form fields.
                _toolCollection.Register(new Tools.TestApprovalTool());

                // Optionally register built-in tools (datetime, calculate, etc.)
                // BuiltInTools.RegisterAll(_toolCollection);

                var dataDir = System.IO.Path.Combine(Application.persistentDataPath, "data", "runs");
                _runStore = new FileRunStore(dataDir);

                // ── Run Store ──
                var resolvedRunDir = System.IO.Path.IsPathRooted(runDataDir)
                    ? runDataDir
                    : System.IO.Path.Combine(Application.persistentDataPath, runDataDir);
                _runStore = new FileRunStore(resolvedRunDir);
                Debug.Log($"[Startup] Run store initialized at: {resolvedRunDir}");

                // ── Agent Configuration ──
                var config = new ReActConfig
                {
                    LlmProvider = _llmProvider,
                    ToolCollections = new []{ _toolCollection },
                    ModelConfig = modelConfig,
                    MaxIterations = maxIterations,
                    SystemPrompt = systemPrompt,
                    Logger = _logger,
                    IncludeSystemPromptEachRequest = true,
                    RunStore = _runStore,
                };

                // ── Create Agent ──
                _agent = new ReActAgent<string>(agentId, agentName, config);

                Debug.Log($"[Startup] Agent '{agentName}' initialized with {_toolCollection.Count} tool(s).");
            }
            catch (Exception exception)
            {
                Debug.LogError($"[Startup] Exception during agent initialization: {exception.Message}\n{exception.StackTrace}");
                throw;
            }
        }

        #endregion

        // Dev only
        private Dictionary<string, string> _env = new();
        void LoadEnvFile()
        {
            // Looks for the file at the project root folder
            var filePath = Path.Combine(Directory.GetCurrentDirectory(), ".env");
            Debug.Log($"[Startup] Loading .env file from: {filePath}");

            if (!File.Exists(filePath))
            {
                Debug.LogWarning(".env file not found at project root.");
                return;
            }

            var lines = File.ReadAllLines(filePath);
            foreach (var line in lines)
            {
                // Skip empty lines or comments
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) 
                    continue;

                var parts = line.Split('=', 2);
                if (parts.Length != 2) 
                    continue;
                var key = parts[0].Trim();
                var value = parts[1].Trim();
                
                // Remove # comments from the value
                var commentIndex = value.IndexOf('#');
                if (commentIndex >= 0)
                {
                    value = value.Substring(0, commentIndex).Trim();
                }
                _env[key] = value;
            }
        }
    }
    
}
