using UnityEngine;
using ZKube.Presentation;

namespace ZKube.Tests.Presentation
{
    public static class Phones
    {
        public const float CompactTopInsetDp = 68, SeekerTopInsetDp = 47;
        public static readonly Rect CompactScreen = new Rect(0, 0, 360, 640), SeekerScreen = new Rect(0, 0, 417, 929);

        public static void Compact(PageShell shell, float density = 1) => Use(shell, CompactScreen, CompactTopInsetDp, density);
        public static void Seeker(PageShell shell, float density = 1) => Use(shell, SeekerScreen, SeekerTopInsetDp, density);
        public static readonly Rect WireframeScreen = new Rect(0, 0, 400, 890);
        public static void WireframeSeeker(PageShell shell, float density = 1) => Use(shell, WireframeScreen, SeekerTopInsetDp, density);
        public const float EmulatorTopInsetDp = 49.5f, EmulatorBottomInsetDp = 41.5f;
        public static readonly Rect EmulatorScreen = new Rect(0, 0, 392.7f, 850.9f);
        public static void EmulatorDefault(PageShell shell, float density = 1) => Use(shell, EmulatorScreen, EmulatorTopInsetDp, density, EmulatorBottomInsetDp);
        public static void CompactOfWidth(PageShell shell, float widthDp, float density = 1) =>
            Use(shell, new Rect(0, 0, widthDp, CompactScreen.height), CompactTopInsetDp, density);

        private static void Use(PageShell shell, Rect screenDp, float topInsetDp, float density, float bottomInsetDp = 0)
        {
            var screen = new Rect(screenDp.x * density, screenDp.y * density, screenDp.width * density, screenDp.height * density);
            shell.Simulate(screen, new Rect(screen.x, screen.y + bottomInsetDp * density, screen.width, screen.height - (topInsetDp + bottomInsetDp) * density));
        }
        public static void Clear(PageShell shell) => shell.EndSimulation();
    }
}
