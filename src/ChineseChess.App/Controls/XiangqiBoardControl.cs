using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ChineseChess.Core.Models;
using ChineseChess.Core.Rules;

namespace ChineseChess.App.Controls;

public sealed class XiangqiBoardControl : FrameworkElement
{
    private const double LogicalMarginX = 46;
    private const double LogicalMarginY = 44;
    private const double LogicalCell = 66;
    private const double LogicalWidth = LogicalMarginX * 2 + LogicalCell * 8;   // 620
    private const double LogicalHeight = LogicalMarginY * 2 + LogicalCell * 9;  // 682

    public const double MoveAnimationDurationMs = 180.0;

    private sealed record MoveAnimationState(
        Move Move,
        Piece? CapturedPiece,
        long StartTimestamp,
        TaskCompletionSource<bool> Completion);

    private XiangqiBoard? _board;
    private Position? _selectedPosition;
    private IReadOnlyList<Move> _legalMoves = [];
    private Move? _lastMove;
    private bool _isFlipped;
    private bool _isInteractive = true;
    private MoveAnimationState? _animation;
    private bool _isRenderingHooked;

    public event EventHandler<Position>? IntersectionClicked;

    public bool IsFlipped
    {
        get => _isFlipped;
        set
        {
            if (_isFlipped != value)
            {
                _isFlipped = value;
                InvalidateVisual();
            }
        }
    }

    public bool IsInteractive
    {
        get => _isInteractive;
        set
        {
            _isInteractive = value;
            Cursor = value ? Cursors.Hand : Cursors.Arrow;
        }
    }

    public XiangqiBoardControl()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Cursor = Cursors.Hand;
        Unloaded += (_, _) => CancelAnimation();
    }

    public Task<bool> AnimateMoveAsync(Move move, Piece? capturedPiece = null)
    {
        CancelAnimation();

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _animation = new MoveAnimationState(move, capturedPiece, Stopwatch.GetTimestamp(), tcs);

        if (!_isRenderingHooked)
        {
            CompositionTarget.Rendering += OnAnimationRendering;
            _isRenderingHooked = true;
        }

        InvalidateVisual();
        return tcs.Task;
    }

    public void CancelAnimation()
    {
        MoveAnimationState? prev = _animation;
        _animation = null;

        if (_isRenderingHooked)
        {
            CompositionTarget.Rendering -= OnAnimationRendering;
            _isRenderingHooked = false;
        }

        if (prev is not null)
        {
            prev.Completion.TrySetResult(false);
            InvalidateVisual();
        }
    }

    private void OnAnimationRendering(object? sender, EventArgs e)
    {
        if (_animation is null)
        {
            CancelAnimation();
            return;
        }

        double elapsedMs = Stopwatch.GetElapsedTime(_animation.StartTimestamp).TotalMilliseconds;
        if (elapsedMs >= MoveAnimationDurationMs)
        {
            MoveAnimationState completed = _animation;
            _animation = null;
            if (_isRenderingHooked)
            {
                CompositionTarget.Rendering -= OnAnimationRendering;
                _isRenderingHooked = false;
            }
            InvalidateVisual();
            completed.Completion.TrySetResult(true);
            return;
        }

        InvalidateVisual();
    }

    public void UpdateState(
        XiangqiBoard board,
        Position? selectedPosition,
        IReadOnlyList<Move> legalMoves,
        Move? lastMove,
        bool isFlipped)
    {
        _board = board;
        _selectedPosition = selectedPosition;
        _legalMoves = legalMoves;
        _lastMove = lastMove;
        _isFlipped = isFlipped;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? LogicalWidth : availableSize.Width;
        double h = double.IsInfinity(availableSize.Height) ? LogicalHeight : availableSize.Height;

        double aspect = LogicalWidth / LogicalHeight;
        if (w / h > aspect)
            w = h * aspect;
        else
            h = w / aspect;

        return new Size(Math.Max(200, w), Math.Max(220, h));
    }

    private (double scale, double offsetX, double offsetY) GetBoardTransform()
    {
        double scale = Math.Min(ActualWidth / LogicalWidth, ActualHeight / LogicalHeight);
        double drawW = LogicalWidth * scale;
        double drawH = LogicalHeight * scale;
        double offsetX = (ActualWidth - drawW) / 2.0;
        double offsetY = (ActualHeight - drawH) / 2.0;
        return (scale, offsetX, offsetY);
    }

    private Point ToCanvasPoint(int row, int col)
    {
        int displayRow = _isFlipped ? (9 - row) : row;
        int displayCol = _isFlipped ? (8 - col) : col;
        return new Point(
            LogicalMarginX + displayCol * LogicalCell,
            LogicalMarginY + displayRow * LogicalCell);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!_isInteractive || _board is null)
            return;

        Point pt = e.GetPosition(this);
        var (scale, offsetX, offsetY) = GetBoardTransform();
        if (scale <= 0.01) return;

        double lx = (pt.X - offsetX) / scale;
        double ly = (pt.Y - offsetY) / scale;

        int displayCol = (int)Math.Round((lx - LogicalMarginX) / LogicalCell);
        int displayRow = (int)Math.Round((ly - LogicalMarginY) / LogicalCell);

        if (displayRow is < 0 or >= 10 || displayCol is < 0 or >= 9)
            return;

        // Ensure click is reasonably close to intersection
        double ix = LogicalMarginX + displayCol * LogicalCell;
        double iy = LogicalMarginY + displayRow * LogicalCell;
        double dx = lx - ix;
        double dy = ly - iy;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist > LogicalCell * 0.48)
            return;

        int row = _isFlipped ? (9 - displayRow) : displayRow;
        int col = _isFlipped ? (8 - displayCol) : displayCol;
        IntersectionClicked?.Invoke(this, new Position(row, col));
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var (scale, offsetX, offsetY) = GetBoardTransform();
        if (scale <= 0.01) return;

        dc.PushTransform(new TranslateTransform(offsetX, offsetY));
        dc.PushTransform(new ScaleTransform(scale, scale));

        DrawBoardBackground(dc);
        DrawGridLines(dc);
        DrawRiverText(dc);
        DrawStarMarks(dc);
        DrawLastMoveHighlight(dc);
        DrawPieces(dc);
        DrawLegalMoveHints(dc);

        dc.Pop();
        dc.Pop();
    }

    private static void DrawBoardBackground(DrawingContext dc)
    {
        var outerRect = new Rect(0, 0, LogicalWidth, LogicalHeight);

        // Warm traditional light wood gradient
        var woodBrush = new LinearGradientBrush(
            Color.FromRgb(245, 224, 179),
            Color.FromRgb(232, 198, 138),
            new Point(0, 0),
            new Point(1, 1));
        woodBrush.Freeze();

        var framePen = new Pen(new SolidColorBrush(Color.FromRgb(122, 76, 36)), 3.0);
        framePen.Freeze();
        dc.DrawRoundedRectangle(woodBrush, framePen, outerRect, 10, 10);

        // Decorative inner border around the grid
        double pad = 7;
        var innerBorderRect = new Rect(
            LogicalMarginX - pad,
            LogicalMarginY - pad,
            LogicalCell * 8 + pad * 2,
            LogicalCell * 9 + pad * 2);
        var innerPen = new Pen(new SolidColorBrush(Color.FromRgb(94, 56, 24)), 2.2);
        innerPen.Freeze();
        dc.DrawRectangle(null, innerPen, innerBorderRect);
    }

    private static void DrawGridLines(DrawingContext dc)
    {
        var linePen = new Pen(new SolidColorBrush(Color.FromRgb(92, 55, 25)), 1.5);
        linePen.Freeze();

        double left = LogicalMarginX;
        double right = LogicalMarginX + LogicalCell * 8;
        double top = LogicalMarginY;
        double bottom = LogicalMarginY + LogicalCell * 9;

        // 10 horizontal lines
        for (int r = 0; r < 10; r++)
        {
            double y = top + r * LogicalCell;
            dc.DrawLine(linePen, new Point(left, y), new Point(right, y));
        }

        // 9 vertical lines (inner 7 broken by river)
        for (int c = 0; c < 9; c++)
        {
            double x = left + c * LogicalCell;
            if (c == 0 || c == 8)
            {
                dc.DrawLine(linePen, new Point(x, top), new Point(x, bottom));
            }
            else
            {
                dc.DrawLine(linePen, new Point(x, top), new Point(x, top + 4 * LogicalCell));
                dc.DrawLine(linePen, new Point(x, top + 5 * LogicalCell), new Point(x, bottom));
            }
        }

        // Nine-palace diagonal lines (top & bottom)
        dc.DrawLine(linePen,
            new Point(left + 3 * LogicalCell, top),
            new Point(left + 5 * LogicalCell, top + 2 * LogicalCell));
        dc.DrawLine(linePen,
            new Point(left + 5 * LogicalCell, top),
            new Point(left + 3 * LogicalCell, top + 2 * LogicalCell));

        dc.DrawLine(linePen,
            new Point(left + 3 * LogicalCell, top + 7 * LogicalCell),
            new Point(left + 5 * LogicalCell, top + 9 * LogicalCell));
        dc.DrawLine(linePen,
            new Point(left + 5 * LogicalCell, top + 7 * LogicalCell),
            new Point(left + 3 * LogicalCell, top + 9 * LogicalCell));
    }

    private void DrawRiverText(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("KaiTi, FangSong, SimSun, Microsoft YaHei"),
            FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var textBrush = new SolidColorBrush(Color.FromRgb(102, 62, 28));
        textBrush.Freeze();

        double riverCenterY = LogicalMarginY + 4.5 * LogicalCell;
        string leftText = _isFlipped ? "汉  界" : "楚  河";
        string rightText = _isFlipped ? "楚  河" : "汉  界";

        var ftLeft = new FormattedText(leftText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            typeface, 30, textBrush, dpi);
        var ftRight = new FormattedText(rightText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            typeface, 30, textBrush, dpi);

        double leftCenterX = LogicalMarginX + 2.0 * LogicalCell;
        double rightCenterX = LogicalMarginX + 6.0 * LogicalCell;

        dc.DrawText(ftLeft, new Point(leftCenterX - ftLeft.Width / 2, riverCenterY - ftLeft.Height / 2));
        dc.DrawText(ftRight, new Point(rightCenterX - ftRight.Width / 2, riverCenterY - ftRight.Height / 2));
    }

    private static void DrawStarMarks(DrawingContext dc)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(92, 55, 25)), 1.3);
        pen.Freeze();

        // Cannon & soldier star positions
        (int r, int c)[] marks =
        [
            (2, 1), (2, 7), (7, 1), (7, 7),
            (3, 0), (3, 2), (3, 4), (3, 6), (3, 8),
            (6, 0), (6, 2), (6, 4), (6, 6), (6, 8)
        ];

        const double gap = 5;
        const double len = 9;

        foreach (var (r, c) in marks)
        {
            double x = LogicalMarginX + c * LogicalCell;
            double y = LogicalMarginY + r * LogicalCell;

            if (c > 0)
            {
                // Top-left & bottom-left L-brackets
                dc.DrawLine(pen, new Point(x - gap, y - gap), new Point(x - gap - len, y - gap));
                dc.DrawLine(pen, new Point(x - gap, y - gap), new Point(x - gap, y - gap - len));
                dc.DrawLine(pen, new Point(x - gap, y + gap), new Point(x - gap - len, y + gap));
                dc.DrawLine(pen, new Point(x - gap, y + gap), new Point(x - gap, y + gap + len));
            }
            if (c < 8)
            {
                // Top-right & bottom-right L-brackets
                dc.DrawLine(pen, new Point(x + gap, y - gap), new Point(x + gap + len, y - gap));
                dc.DrawLine(pen, new Point(x + gap, y - gap), new Point(x + gap, y - gap - len));
                dc.DrawLine(pen, new Point(x + gap, y + gap), new Point(x + gap + len, y + gap));
                dc.DrawLine(pen, new Point(x + gap, y + gap), new Point(x + gap, y + gap + len));
            }
        }
    }

    private void DrawLastMoveHighlight(DrawingContext dc)
    {
        if (_lastMove is null) return;

        var pen = new Pen(new SolidColorBrush(Color.FromRgb(25, 118, 210)), 2.6);
        pen.Freeze();

        DrawCornerBrackets(dc, ToCanvasPoint(_lastMove.From.Row, _lastMove.From.Col), 28, 10, pen);
        DrawCornerBrackets(dc, ToCanvasPoint(_lastMove.To.Row, _lastMove.To.Col), 30, 11, pen);
    }

    private static void DrawCornerBrackets(DrawingContext dc, Point center, double half, double arm, Pen pen)
    {
        double l = center.X - half;
        double r = center.X + half;
        double t = center.Y - half;
        double b = center.Y + half;

        // Top-left
        dc.DrawLine(pen, new Point(l, t), new Point(l + arm, t));
        dc.DrawLine(pen, new Point(l, t), new Point(l, t + arm));
        // Top-right
        dc.DrawLine(pen, new Point(r, t), new Point(r - arm, t));
        dc.DrawLine(pen, new Point(r, t), new Point(r, t + arm));
        // Bottom-left
        dc.DrawLine(pen, new Point(l, b), new Point(l + arm, b));
        dc.DrawLine(pen, new Point(l, b), new Point(l, b - arm));
        // Bottom-right
        dc.DrawLine(pen, new Point(r, b), new Point(r - arm, b));
        dc.DrawLine(pen, new Point(r, b), new Point(r, b - arm));
    }

    private void DrawPieces(DrawingContext dc)
    {
        if (_board is null) return;

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("KaiTi, SimSun, Microsoft YaHei"),
            FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        var shadowBrush = new SolidColorBrush(Color.FromArgb(72, 40, 24, 10));
        shadowBrush.Freeze();

        var pieceFill = new RadialGradientBrush(
            Color.FromRgb(255, 250, 238),
            Color.FromRgb(242, 224, 188));
        pieceFill.GradientOrigin = new Point(0.35, 0.3);
        pieceFill.Freeze();

        var outerRimPen = new Pen(new SolidColorBrush(Color.FromRgb(140, 96, 50)), 2.0);
        outerRimPen.Freeze();

        var redBrush = new SolidColorBrush(Color.FromRgb(186, 26, 26));
        redBrush.Freeze();
        var redRingPen = new Pen(redBrush, 1.8);
        redRingPen.Freeze();

        var blackBrush = new SolidColorBrush(Color.FromRgb(28, 36, 46));
        blackBrush.Freeze();
        var blackRingPen = new Pen(blackBrush, 1.8);
        blackRingPen.Freeze();

        var selectedPen = new Pen(new SolidColorBrush(Color.FromRgb(235, 165, 0)), 3.8);
        selectedPen.Freeze();

        const double radius = 27.5;
        MoveAnimationState? anim = _animation;
        Position? animatedTo = anim?.Move.To;

        for (int r = 0; r < XiangqiBoard.Rows; r++)
        {
            for (int c = 0; c < XiangqiBoard.Cols; c++)
            {
                if (animatedTo is { } target && target.Row == r && target.Col == c)
                {
                    // Draw captured piece underneath while the moving piece is still sliding in
                    if (anim?.CapturedPiece is { IsEmpty: false } captured)
                    {
                        DrawSinglePiece(dc, captured, ToCanvasPoint(r, c), isSelected: false, lifted: false,
                            radius, shadowBrush, pieceFill, outerRimPen, redBrush, redRingPen, blackBrush, blackRingPen,
                            selectedPen, typeface, dpi);
                    }
                    continue;
                }

                Piece piece = _board[r, c];
                if (piece.IsEmpty) continue;

                Point center = ToCanvasPoint(r, c);
                bool isSelected = _selectedPosition is { } sel && sel.Row == r && sel.Col == c;

                DrawSinglePiece(dc, piece, center, isSelected, lifted: false,
                    radius, shadowBrush, pieceFill, outerRimPen, redBrush, redRingPen, blackBrush, blackRingPen,
                    selectedPen, typeface, dpi);
            }
        }

        // Draw moving piece on top with smooth cubic ease-out
        if (anim is not null)
        {
            double elapsedMs = Stopwatch.GetElapsedTime(anim.StartTimestamp).TotalMilliseconds;
            double t = Math.Clamp(elapsedMs / MoveAnimationDurationMs, 0.0, 1.0);
            double eased = 1.0 - Math.Pow(1.0 - t, 3.0);

            Point fromPt = ToCanvasPoint(anim.Move.From.Row, anim.Move.From.Col);
            Point toPt = ToCanvasPoint(anim.Move.To.Row, anim.Move.To.Col);
            var currentPt = new Point(
                fromPt.X + (toPt.X - fromPt.X) * eased,
                fromPt.Y + (toPt.Y - fromPt.Y) * eased);

            DrawSinglePiece(dc, anim.Move.MovedPiece, currentPt, isSelected: false, lifted: true,
                radius, shadowBrush, pieceFill, outerRimPen, redBrush, redRingPen, blackBrush, blackRingPen,
                selectedPen, typeface, dpi);
        }
    }

    private static void DrawSinglePiece(
        DrawingContext dc,
        Piece piece,
        Point center,
        bool isSelected,
        bool lifted,
        double radius,
        Brush shadowBrush,
        Brush pieceFill,
        Pen outerRimPen,
        Brush redBrush,
        Pen redRingPen,
        Brush blackBrush,
        Pen blackRingPen,
        Pen selectedPen,
        Typeface typeface,
        double dpi)
    {
        if (isSelected)
        {
            dc.DrawEllipse(null, selectedPen, center, radius + 3.2, radius + 3.2);
        }

        // Soft shadow (slightly larger offset while piece is lifted during slide animation)
        double shadowOffsetX = lifted ? 4.2 : 2.2;
        double shadowOffsetY = lifted ? 5.5 : 3.0;
        dc.DrawEllipse(shadowBrush, null, new Point(center.X + shadowOffsetX, center.Y + shadowOffsetY), radius, radius);

        // Piece disc
        dc.DrawEllipse(pieceFill, outerRimPen, center, radius, radius);

        // Inner ring
        Pen ringPen = piece.Color == PieceColor.Red ? redRingPen : blackRingPen;
        dc.DrawEllipse(null, ringPen, center, radius - 4.5, radius - 4.5);

        // Character
        Brush textBrush = piece.Color == PieceColor.Red ? redBrush : blackBrush;
        var ft = new FormattedText(
            piece.ChineseChar,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            31,
            textBrush,
            dpi);

        dc.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2 - 1));
    }

    private void DrawLegalMoveHints(DrawingContext dc)
    {
        if (_legalMoves.Count == 0 || _board is null) return;

        var dotBrush = new SolidColorBrush(Color.FromArgb(200, 46, 139, 87));
        dotBrush.Freeze();
        var capturePen = new Pen(new SolidColorBrush(Color.FromArgb(220, 220, 53, 69)), 3.2);
        capturePen.Freeze();

        foreach (Move m in _legalMoves)
        {
            Point center = ToCanvasPoint(m.To.Row, m.To.Col);
            if (_board[m.To].IsEmpty)
            {
                dc.DrawEllipse(dotBrush, null, center, 8.5, 8.5);
            }
            else
            {
                dc.DrawEllipse(null, capturePen, center, 29.5, 29.5);
            }
        }
    }
}
