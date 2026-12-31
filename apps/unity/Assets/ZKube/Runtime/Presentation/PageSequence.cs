using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZKube.Presentation
{
    public sealed class PageSequence : MonoBehaviour
    {
        private readonly List<(float start, float seconds, Action<float> apply)> steps = new List<(float, float, Action<float>)>();
        private float began = float.NaN;
        public bool Playing => steps.Count != 0;
        public event Action Finished;

        public void Add(float start, float seconds, Action<float> apply)
        {
            steps.Add((start, Mathf.Max(.001f, seconds), apply));
            apply(0);
            if (float.IsNaN(began)) began = Time.unscaledTime;
        }

        public void Finish()
        {
            if (steps.Count == 0) return;
            foreach (var step in steps) step.apply(1);
            steps.Clear();
            Finished?.Invoke();
        }

        private void Update()
        {
            if (steps.Count == 0) return;
            float now = Time.unscaledTime - began;
            bool done = true;
            foreach (var step in steps)
            {
                float t = Mathf.Clamp01((now - step.start) / step.seconds);
                step.apply(t);
                done &= t >= 1;
            }
            if (done) Finish();
        }

        public static float EaseOut(float t) => 1 - (1 - t) * (1 - t);
        public static float EaseOutBack(float t) { const float c = 1.70158f; float u = t - 1; return 1 + (c + 1) * u * u * u + c * u * u; }
        public static float Ignite(float t) => t < .6f ? Mathf.Lerp(.6f, 1.15f, EaseOut(t / .6f)) : Mathf.Lerp(1.15f, 1, (t - .6f) / .4f);

        public static void ScaleAbout(RectTransform piece, Vector2 placed, Vector2 pivot, float scale)
        {
            var corners = new Vector3[4]; ((RectTransform)piece.parent).GetWorldCorners(corners);
            piece.localScale = new Vector3(scale, scale, 1);
            piece.anchoredPosition = scale * placed + (1 - scale) * (pivot - (Vector2)corners[0]);
        }
    }
}
