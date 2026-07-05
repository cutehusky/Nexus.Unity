using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UniVRM10;

namespace Agent
{
    /// <summary>
    /// Controls a VRM 1.x character's facial expressions and emotions.
    /// Provides high-level methods for setting emotions with smooth transitions.
    /// 
    /// Attach this to the root GameObject of your VRM 1.x model
    /// (requires a Vrm10Instance component).
    /// 
    /// Uses Vrm10Instance.Runtime.Expression.SetWeight() to control expressions,
    /// which integrates with VRM 1.x's per-frame processing pipeline.
    /// </summary>
    [RequireComponent(typeof(Vrm10Instance))]
    public class VrmController : MonoBehaviour
    {
        [Header("VRM Setup")]
        [SerializeField] private Vrm10Instance vrmInstance;

        [Header("Emotion Settings")]
        [SerializeField] private float emotionTransitionSpeed = 3f;
        [SerializeField] private float blinkIntervalMin = 2f;
        [SerializeField] private float blinkIntervalMax = 6f;
        [SerializeField] private bool autoBlink = true;

        [Header("Auto Reset")]
        [Tooltip("Seconds before emotion auto-resets to neutral. 0 = disabled.")]
        [SerializeField] private float emotionAutoResetDelay = 0f;

        // Current active emotion state
        private ExpressionPreset _currentEmotion = ExpressionPreset.neutral;
        private float _currentIntensity;
        private Coroutine _transitionCoroutine;
        private Coroutine _blinkCoroutine;
        private Coroutine _autoResetCoroutine;

        // Expression preset name → ExpressionPreset mapping
        private static readonly Dictionary<string, ExpressionPreset> PresetMap = new()
        {
            { "neutral", ExpressionPreset.neutral },
            { "joy", ExpressionPreset.happy },
            { "happy", ExpressionPreset.happy },
            { "angry", ExpressionPreset.angry },
            { "sorrow", ExpressionPreset.sad },
            { "sad", ExpressionPreset.sad },
            { "fun", ExpressionPreset.relaxed },
            { "relaxed", ExpressionPreset.relaxed },
            { "surprised", ExpressionPreset.surprised },
            { "blink", ExpressionPreset.blink },
            { "blink_l", ExpressionPreset.blinkLeft },
            { "blink_r", ExpressionPreset.blinkRight },
            { "lookup", ExpressionPreset.lookUp },
            { "lookdown", ExpressionPreset.lookDown },
            { "lookleft", ExpressionPreset.lookLeft },
            { "lookright", ExpressionPreset.lookRight },
            { "aa", ExpressionPreset.aa },
            { "ih", ExpressionPreset.ih },
            { "i", ExpressionPreset.ih },
            { "ou", ExpressionPreset.ou },
            { "u", ExpressionPreset.ou },
            { "ee", ExpressionPreset.ee },
            { "e", ExpressionPreset.ee },
            { "oh", ExpressionPreset.oh },
            { "o", ExpressionPreset.oh },
        };

        // Primary emotion presets (excluding viseme, LookAt, blink)
        public static readonly string[] EmotionNames =
        {
            "neutral", "joy", "angry", "sorrow", "fun", "surprised"
        };

        /// <summary>Currently active emotion preset.</summary>
        public ExpressionPreset CurrentEmotion => _currentEmotion;

        /// <summary>Currently active emotion intensity (0–1).</summary>
        public float CurrentIntensity => _currentIntensity;

        /// <summary>Fired when the emotion changes. Parameter: (presetName, intensity).</summary>
        public event Action<string, float> OnEmotionChanged;

        private void Awake()
        {
            if (vrmInstance == null)
                vrmInstance = GetComponent<Vrm10Instance>();
        }

        private void Start()
        {
            if (vrmInstance == null || vrmInstance.Runtime == null)
            {
                Debug.LogError("[VrmAgentController] Vrm10Instance or its Runtime is not available!");
                enabled = false;
                return;
            }

            // Start auto-blink coroutine
            if (autoBlink)
                StartBlinking();
        }

        private void OnEnable()
        {
            if (autoBlink && vrmInstance != null && vrmInstance.Runtime != null)
                StartBlinking();
        }

        private void OnDisable()
        {
            StopBlinking();
        }

        #region Public API

        /// <summary>
        /// Sets the character's emotion with a smooth transition.
        /// </summary>
        /// <param name="presetName">
        /// Emotion name. Supported values:
        ///   neutral, joy/happy, angry, sorrow/sad, fun/relaxed, surprised
        /// </param>
        /// <param name="intensity">Emotion intensity from 0 to 1.</param>
        public void SetEmotion(string presetName, float intensity)
        {
            intensity = Mathf.Clamp01(intensity);

            if (!PresetMap.TryGetValue(presetName.ToLowerInvariant(), out var preset))
            {
                Debug.LogWarning($"[VrmAgentController] Unknown emotion preset: '{presetName}'");
                return;
            }

            SetEmotionInternal(preset, intensity);
        }

        /// <summary>
        /// Sets the character's emotion with a smooth transition using the enum directly.
        /// </summary>
        public void SetEmotion(ExpressionPreset preset, float intensity)
        {
            intensity = Mathf.Clamp01(intensity);
            SetEmotionInternal(preset, intensity);
        }

        /// <summary>
        /// Sets an expression weight immediately via VRM 1.x runtime.
        /// </summary>
        public void SetExpressionImmediate(ExpressionPreset preset, float value)
        {
            if (vrmInstance?.Runtime?.Expression == null) return;

            var key = ExpressionKey.CreateFromPreset(preset);
            vrmInstance.Runtime.Expression.SetWeight(key, value);
        }

        /// <summary>
        /// Resets all expression weights to zero.
        /// </summary>
        public void ResetAllExpressions()
        {
            if (vrmInstance?.Runtime?.Expression == null) return;

            // Reset known presets via the runtime expression keys
            var keys = vrmInstance.Runtime.Expression.ExpressionKeys;
            foreach (var key in keys)
            {
                vrmInstance.Runtime.Expression.SetWeight(key, 0f);
            }

            _currentEmotion = ExpressionPreset.neutral;
            _currentIntensity = 0f;
        }

        /// <summary>
        /// Triggers a single blink animation.
        /// </summary>
        public void Blink()
        {
            if (vrmInstance?.Runtime?.Expression == null) return;
            StartCoroutine(BlinkRoutine());
        }

        #endregion

        #region Internal

        private void SetEmotionInternal(ExpressionPreset preset, float intensity)
        {
            if (_transitionCoroutine != null)
                StopCoroutine(_transitionCoroutine);

            _transitionCoroutine = StartCoroutine(TransitionToEmotion(preset, intensity));

            // Cancel any pending auto-reset
            if (_autoResetCoroutine != null)
            {
                StopCoroutine(_autoResetCoroutine);
                _autoResetCoroutine = null;
            }

            // Schedule auto-reset only for non-neutral emotions with positive intensity
            if (emotionAutoResetDelay > 0f && intensity > 0f && preset != ExpressionPreset.neutral)
            {
                _autoResetCoroutine = StartCoroutine(AutoResetAfterDelay());
            }
        }

        private IEnumerator AutoResetAfterDelay()
        {
            yield return new WaitForSeconds(emotionAutoResetDelay);
            _autoResetCoroutine = null;

            // Transition back to neutral
            SetEmotionInternal(ExpressionPreset.neutral, 0f);
        }

        private IEnumerator TransitionToEmotion(ExpressionPreset targetPreset, float targetIntensity)
        {
            // Snapshot current values
            var startIntensity = _currentIntensity;
            var startPreset = _currentEmotion;
            var elapsed = 0f;

            // Duration based on transition speed
            var duration = Mathf.Abs(targetIntensity - startIntensity) > 0.01f
                ? 1f / emotionTransitionSpeed
                : 0.1f;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                var t = elapsed / duration;
                var smoothT = t * t * (3f - 2f * t); // Smoothstep

                // Lerp between old emotion and new emotion
                var currentIntensity = Mathf.Lerp(startIntensity, targetIntensity, smoothT);

                // Clear previous expression, apply new one
                ApplyExpressionWeight(startPreset, 0f);
                ApplyExpressionWeight(targetPreset, currentIntensity);

                _currentIntensity = currentIntensity;
                yield return null;
            }

            // Ensure final state
            ApplyExpressionWeight(startPreset, 0f);
            ApplyExpressionWeight(targetPreset, targetIntensity);

            _currentEmotion = targetPreset;
            _currentIntensity = targetIntensity;
            _transitionCoroutine = null;

            OnEmotionChanged?.Invoke(targetPreset.ToString(), targetIntensity);
        }

        private void ApplyExpressionWeight(ExpressionPreset preset, float value)
        {
            if (vrmInstance?.Runtime?.Expression == null) return;

            var key = ExpressionKey.CreateFromPreset(preset);
            vrmInstance.Runtime.Expression.SetWeight(key, value);
        }

        private void StartBlinking()
        {
            if (_blinkCoroutine != null)
                StopCoroutine(_blinkCoroutine);
            _blinkCoroutine = StartCoroutine(BlinkLoop());
        }

        private void StopBlinking()
        {
            if (_blinkCoroutine != null)
            {
                StopCoroutine(_blinkCoroutine);
                _blinkCoroutine = null;
            }
        }

        private IEnumerator BlinkLoop()
        {
            while (true)
            {
                var waitTime = UnityEngine.Random.Range(blinkIntervalMin, blinkIntervalMax);
                yield return new WaitForSeconds(waitTime);
                yield return BlinkRoutine();
            }
        }

        private IEnumerator BlinkRoutine()
        {
            if (vrmInstance?.Runtime?.Expression == null) yield break;

            const float blinkDuration = 0.1f;
            var blinkKey = ExpressionKey.CreateFromPreset(ExpressionPreset.blink);

            // Close
            var elapsed = 0f;
            while (elapsed < blinkDuration)
            {
                elapsed += Time.deltaTime;
                var t = elapsed / blinkDuration;
                vrmInstance.Runtime.Expression.SetWeight(blinkKey, t);
                yield return null;
            }

            vrmInstance.Runtime.Expression.SetWeight(blinkKey, 1f);

            // Open
            elapsed = 0f;
            while (elapsed < blinkDuration)
            {
                elapsed += Time.deltaTime;
                var t = 1f - (elapsed / blinkDuration);
                vrmInstance.Runtime.Expression.SetWeight(blinkKey, t);
                yield return null;
            }

            vrmInstance.Runtime.Expression.SetWeight(blinkKey, 0f);
        }

        #endregion
    }
}
