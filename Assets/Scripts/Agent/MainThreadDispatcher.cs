using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Agent
{
    /// <summary>
    /// Captures Unity's main-thread SynchronizationContext so that
    /// background threads (e.g., agent tool execution, LLM streaming)
    /// can dispatch actions back to the main thread safely.
    /// 
    /// Usage:
    ///   await MainThreadDispatcher.RunOnMainThread(() => {
    ///       transform.position = newPos; // safe here
    ///   });
    /// 
    /// Or fire-and-forget:
    ///   MainThreadDispatcher.PostOnMainThread(() => {
    ///       Debug.Log("Runs on main thread");
    ///   });
    /// </summary>
    public static class MainThreadDispatcher
    {
        private static SynchronizationContext _mainContext;
        private static int _mainThreadId;

        /// <summary>
        /// Whether the current thread is the Unity main thread.
        /// </summary>
        public static bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;

        /// <summary>
        /// Must be called once from the Unity main thread (e.g., in a MonoBehaviour Awake/Start).
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            _mainContext = SynchronizationContext.Current;
            _mainThreadId = Environment.CurrentManagedThreadId;

            if (_mainContext == null)
            {
                // Create a UnitySynchronizationContext if none exists
                _mainContext = new SynchronizationContext();
            }

            Debug.Log($"[MainThreadDispatcher] Initialized on thread {_mainThreadId}");
        }

        /// <summary>
        /// Posts an action to run on the Unity main thread (fire-and-forget).
        /// Safe to call from any thread.
        /// </summary>
        public static void PostOnMainThread(Action action)
        {
            if (action == null) return;

            if (IsMainThread)
            {
                action();
                return;
            }

            _mainContext?.Post(_ => action(), null);
        }

        /// <summary>
        /// Posts an action to run on the Unity main thread and awaits its completion.
        /// Safe to call from any thread.
        /// </summary>
        public static Task RunOnMainThread(Action action)
        {
            if (action == null) return Task.CompletedTask;

            if (IsMainThread)
            {
                action();
                return Task.CompletedTask;
            }

            var tcs = new TaskCompletionSource<bool>();
            _mainContext?.Post(_ =>
            {
                try
                {
                    action();
                    tcs.SetResult(true);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }, null);
            return tcs.Task;
        }

        /// <summary>
        /// Posts a function to run on the Unity main thread and returns its result.
        /// Safe to call from any thread.
        /// </summary>
        public static Task<T> RunOnMainThread<T>(Func<T> func)
        {
            if (func == null) return Task.FromResult(default(T));

            if (IsMainThread)
            {
                return Task.FromResult(func());
            }

            var tcs = new TaskCompletionSource<T>();
            _mainContext?.Post(_ =>
            {
                try
                {
                    var result = func();
                    tcs.SetResult(result);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }, null);
            return tcs.Task;
        }
    }
}
