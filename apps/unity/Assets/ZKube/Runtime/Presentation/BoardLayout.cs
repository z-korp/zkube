using UnityEngine;

namespace ZKube.Presentation
{
    public readonly struct BoardLayout
    {
        public const float MinimumTouchDp = 48, CompactHeightDp = 780;
        public const float RimDp = 4;
        private static float TrayInsetDp(bool compact) => compact ? 4 : 6;
        private static float LabelGapDp(bool compact) => compact ? 16 : 26;
        public static float DefaultHeaderDp(bool compact) => compact ? 156 : 222;
        public const float SideDp = 4;
        public static float WidestCellDp(float widthDp) => Mathf.Min(96, (widthDp - 2 * SideDp - 2 * RimDp) / 8);
        private static float BottomDp(bool compact) => compact ? 4 : 16;
        private static float RowGapDp(bool compact, float k) => compact ? 4 : 14 * k;
        public const float RowDp = 382.7f, EarnDp = 50, TabletDp = 60, PauseDp = 44;
        public static float CanvasTouchSize(float preferred, float density, float canvasScale)
        {
            if (float.IsNaN(density) || float.IsInfinity(density) || density <= 0 || float.IsNaN(canvasScale) || float.IsInfinity(canvasScale) || canvasScale <= 0)
                throw new System.ArgumentOutOfRangeException("display metrics");
            return Mathf.Max(preferred, MinimumTouchDp * density / canvasScale);
        }
        public readonly Rect Frame, Rim, Board, Tray, Preview, EarnPanel, PauseFace, PauseButton, GuardianButton, RerollButton;
        public readonly float Cell, Density, Header, Footer, TrayInset, RowScale;
        public readonly float BelowHeader;
        public readonly bool Compact;
        public BoardLayout(Rect safeArea, float density, float headerPixels = 0, float earnPixels = 0, float labelPixels = 0)
        {
            Density = Mathf.Max(.5f, density);
            float d = Density;
            Frame = safeArea;
            Compact = safeArea.height / d < CompactHeightDp;
            Header = headerPixels > 0 ? headerPixels : DefaultHeaderDp(Compact) * d;
            float row = Mathf.Min(safeArea.width / d - 16, RowDp);
            RowScale = row / RowDp;
            float k = RowScale, earn = Mathf.Max(EarnDp * k * d, earnPixels);
            float lift = Compact ? 0 : -5;
            Footer = RowGapDp(Compact, k) * d + Mathf.Max((TabletDp + lift) * k * d, earn) + BottomDp(Compact) * d;
            TrayInset = TrayInsetDp(Compact) * d;
            float rim = RimDp * d;
            float label = Mathf.Max(LabelGapDp(Compact) * d, labelPixels);
            BelowHeader = Footer + 2 * rim + label + 2 * TrayInset;
            float stack = Header + BelowHeader;
            Cell = Mathf.Max(1, Mathf.Floor(Mathf.Min(WidestCellDp(safeArea.width / d) * d, (safeArea.height - stack) / 11)));
            float top = safeArea.yMax - Header - rim;
            Board = new Rect(safeArea.center.x - 4 * Cell, top - 10 * Cell, 8 * Cell, 10 * Cell);
            Rim = new Rect(Board.x - rim, Board.y - rim, Board.width + 2 * rim, Board.height + 2 * rim);
            Tray = new Rect(Rim.x, Rim.y - label - Cell - 2 * TrayInset, Rim.width, Cell + 2 * TrayInset);
            Preview = new Rect(Board.x, Tray.y + TrayInset, 8 * Cell, Cell);
            float width = Mathf.Max(Rim.width, row * d), left = safeArea.center.x - width / 2, rowTop = Tray.y - RowGapDp(Compact, k) * d;
            float X(float dp) => left + dp * width / RowDp;
            Rect Square(float x, float fromRowTop, float size) => new Rect(x, rowTop - (fromRowTop + size) * k * d, size * k * d, size * k * d);
            Rect Touch(Rect face)
            {
                float size = Mathf.Max(face.width, MinimumTouchDp * d);
                return new Rect(face.center.x - size / 2, face.center.y - size / 2, size, size);
            }
            PauseFace = Square(X(2), 3, PauseDp); PauseButton = Touch(PauseFace);
            GuardianButton = Touch(Square(X(234), lift, TabletDp)); RerollButton = Touch(Square(X(306), lift, TabletDp));
            float earnLeft = Mathf.Max(X(54), PauseButton.xMax);
            EarnPanel = new Rect(earnLeft, rowTop - earn, X(54) + 170 * k * d - earnLeft, earn);
        }
        public Vector2 CellCenter(int row, int start, int width = 1)
            => new Vector2(Board.x + (start + width * .5f) * Cell, Board.y + (row + .5f) * Cell);
        public Rect BlockRect(float x, float y, int width) =>
            new Rect(x + .03f * Cell, y + .03f * Cell, width * Cell - .06f * Cell, .94f * Cell);
        public bool TryCell(Vector2 screen, out int row, out int column)
        {
            row = Mathf.FloorToInt((screen.y - Board.y) / Cell);
            column = Mathf.FloorToInt((screen.x - Board.x) / Cell);
            return Board.Contains(screen) && row >= 0 && row < 10 && column >= 0 && column < 8;
        }
    }
}
