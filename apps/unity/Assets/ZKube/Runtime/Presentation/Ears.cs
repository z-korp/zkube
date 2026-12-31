using UnityEngine;

namespace ZKube.Presentation
{
    public static class Ears
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Listen() => Object.DontDestroyOnLoad(new GameObject("Ears", typeof(AudioListener)));
    }
}
