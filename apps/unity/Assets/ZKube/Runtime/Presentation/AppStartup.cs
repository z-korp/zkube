using ZKube.Core.Generated;
using System;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ZKube.Presentation
{
    public abstract class AppIdentity : MonoBehaviour
    {
        public abstract void Open(AppStartup startup);
        public abstract Task Close();
        public virtual string UnavailableMessage(Exception error) =>
            Words.StartupUnavailable(Application.productName);
    }

    [Serializable] public sealed class AppStartupConfiguration
    {
        public AppIdentity Identity;
        public TMP_FontAsset DisplayFont, BodyFont;
        public float TextScale, DisplayDensity;
    }

    public sealed class AppStartup : MonoBehaviour
    {
        public AppStartupConfiguration Configuration = new AppStartupConfiguration();
        private AppShell unavailable;
        private Task cleanup, stopped;
        private bool stopping;
        public string UnavailableText { get; private set; }
        public LaunchScreen Launch { get; private set; }
        private bool FirstPageDrawn()
        {
            if (unavailable != null) return true;
            foreach (var shell in FindObjectsByType<PageShell>(FindObjectsSortMode.None))
                if (!shell.Loading && shell.Page != null && shell.Page.childCount > 0) return true;
            return false;
        }
        public float TextScale => Configuration.TextScale == 0 ? AppPreferences.TextScale :
            BoardController.SupportedTextScale(Configuration.TextScale);
        public float? DisplayDensity => Configuration.DisplayDensity == 0 ? (float?)null : Configuration.DisplayDensity;

        public const int FrameRate = 60;
        private void Start()
        {
            if (stopping) return;
            Application.targetFrameRate = FrameRate;
            Words.Use(AppPreferences.Language);
            StartCoroutine(ReleaseLaunchWindow());
            try
            {
                if (EventSystem.current == null)
                    new GameObject("Application input", typeof(EventSystem), typeof(StandaloneInputModule)).transform.SetParent(transform, false);
                if (Configuration.Identity == null) throw new InvalidOperationException("Application identity is missing");
                Configuration.Identity.Open(this);
                Launch = LaunchScreen.Create(transform, FirstPageDrawn, DisplayDensity ?? BoardController.ReadDisplayDensity());
#if UNITY_WEBGL && !UNITY_EDITOR
                StartCoroutine(ReportFirstPage());
#endif
            }
            catch (Exception error)
            {
                _ = CloseIdentity();
                UnavailableText = Configuration.Identity == null ? Words.StartupFailed : Configuration.Identity.UnavailableMessage(error);
                var root = new GameObject("Application unavailable"); root.transform.SetParent(transform, false);
                unavailable = root.AddComponent<AppShell>(); unavailable.Initialize(Application.productName);
                var label = AppShell.Rect("Unavailable status", unavailable.Content).gameObject.AddComponent<TextMeshProUGUI>();
                label.font = Configuration.BodyFont ?? TMP_Settings.defaultFontAsset;
                label.fontSize = 24 * TextScale; label.text = UnavailableText; label.color = Color.white;
                label.gameObject.AddComponent<LayoutElement>().preferredHeight = 160 * TextScale;
                Debug.LogWarning("Application unavailable: " + error.GetType().Name);
            }
        }
#if UNITY_WEBGL && !UNITY_EDITOR
        private System.Collections.IEnumerator ReportFirstPage()
        {
            while (Launch != null) yield return null;
            if (FirstPageDrawn()) Debug.Log("ZKUBE_FIRST_PAGE");
        }
#endif
        public bool LaunchWindowReleased { get; private set; }
        private System.Collections.IEnumerator ReleaseLaunchWindow()
        {
            yield return null; yield return new WaitForEndOfFrame(); yield return null;
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var window = new AndroidJavaClass("com.zkorp.zkube.launch.LaunchWindow"))
                window.CallStatic("release", activity);
#endif
            LaunchWindowReleased = true;
        }
        public Task StopAsync()
        {
            if (stopped != null) return stopped;
            stopping = true; unavailable?.Show(false);
            foreach (var canvas in GetComponentsInChildren<Canvas>()) canvas.gameObject.SetActive(false);
            return stopped = CloseIdentity();
        }
        private Task CloseIdentity() => cleanup ??= Close();
        private async Task Close()
        {
            try { if (!ReferenceEquals(Configuration.Identity, null)) await Configuration.Identity.Close(); }
            catch (Exception error) { Debug.LogException(error); }
        }
        private void OnApplicationPause(bool paused) { if (unavailable != null && !stopping) unavailable.Show(!paused); }
        private void OnDestroy() { _ = StopAsync(); }
    }
}
