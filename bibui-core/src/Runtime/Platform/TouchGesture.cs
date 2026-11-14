namespace Bibui.Core.Runtime.Platform;

/// <summary>
/// One finger on the screen, told as the runtime understands a pointer: a tap
/// is a click, a drag up or down scrolls the page under it (and goes on
/// scrolling after the finger leaves, slowing as UIScrollView does), a drag
/// across drags what it started on (a slider, a selection), and a finger held
/// still is a right click (a context menu). A pen is a mouse: it presses at
/// once and drags. A touch screen's host hands it the finger's positions and
/// times (the iOS host from UITouch, the browser host from touch pointer
/// events) and ticks it each frame while <see cref="NeedsTicks"/>.
///
/// <para>Why the direction decides: the runtime has no gesture arena, so the
/// platform cannot ask what is under the finger whether it wants the drag. A
/// page scrolls up and down, and what drags under a finger (a slider, a
/// selection of text) mostly drags across, so the first movement past
/// <see cref="Slop"/> chooses. Across, the host is asked once
/// (<see cref="ScrollsAcross"/>) whether the finger is on something that
/// scrolls that way (a code block, a wide table): then it scrolls it. A scroll
/// keeps to the direction it started in, as UIScrollView's does.</para>
///
/// <para>Positions are in logical px (UIKit's points, CSS pixels), the window's
/// coordinates; times in seconds, from any clock that only goes forward.</para>
/// </summary>
public sealed class TouchGesture
{
    /// <summary>How far a finger moves before it is a drag and not a tap, in points (UIKit's own is about 10).</summary>
    public const float Slop = 10f;

    /// <summary>How long a finger is held still to be a right click, in seconds (UIKit's long press is 0.5).</summary>
    public const double HoldTime = 0.5;

    /// <summary>A notch of the wheel, in logical px, as the runtime counts a <see cref="WindowEventKind.Scroll"/>.</summary>
    public const float Notch = 32f;

    private readonly Action<WindowEvent> _emit;
    private readonly Momentum _momentum = new();

    private enum Phase { None, Pending, Scrolling, Dragging, Held }

    private Phase _phase;
    private PointerKind _kind;
    private bool _lockX, _lockY;   // a scroll that started up or down moves only along Y; one across, only along X
    private float _startX, _startY, _lastX, _lastY;
    private double _startTime, _lastTime;
    private readonly VelocityTracker _velocity = new();

    /// <param name="emit">Where the events go: the window's queue.</param>
    public TouchGesture(Action<WindowEvent> emit) => _emit = emit;

    /// <summary>
    /// Whether a finger first moving across at this point (logical px) is on
    /// something that scrolls across, which it then scrolls rather than
    /// drags: the runtime's <see cref="BibuiRuntime.ScrollsAcrossAt"/>. None:
    /// a finger across always drags.
    /// </summary>
    public Func<float, float, bool>? ScrollsAcross { get; set; }

    /// <summary>Whether a fling is still scrolling, or a held finger waits: the window should keep ticking.</summary>
    public bool NeedsTicks => _momentum.IsMoving || _phase == Phase.Pending;

    /// <summary>A finger (or pen) touched down at <paramref name="x"/>, <paramref name="y"/>. A second while one is down is ignored.</summary>
    public void Began(float x, float y, double time, PointerKind kind = PointerKind.Touch)
    {
        if (_phase != Phase.None) return;
        // A touch stops a fling, as a finger stops a scrolling page; it is not a tap on what passes under it.
        bool stoppedFling = _momentum.IsMoving;
        _momentum.Stop();
        (_kind, _startX, _startY, _lastX, _lastY, _startTime, _lastTime) = (kind, x, y, x, y, time, time);
        _velocity.Clear();
        _velocity.Add(x, y, time);
        if (kind == PointerKind.Pen)
        {
            // A pen is precise and hovers: it presses where it lands.
            _phase = Phase.Dragging;
            Emit(WindowEventKind.MouseMove, x, y, MouseButton.Left);
            Emit(WindowEventKind.MouseDown, x, y, MouseButton.Left);
            return;
        }
        _phase = stoppedFling ? Phase.Scrolling : Phase.Pending;
        (_lockX, _lockY) = (false, false);
    }

    /// <summary>The finger moved to <paramref name="x"/>, <paramref name="y"/>.</summary>
    public void Moved(float x, float y, double time)
    {
        if (_phase is Phase.None or Phase.Held) return;
        _velocity.Add(x, y, time);
        if (_phase == Phase.Pending)
        {
            float dx = x - _startX, dy = y - _startY;
            if (dx * dx + dy * dy < Slop * Slop) return;
            bool across = MathF.Abs(dy) < MathF.Abs(dx);
            if (!across || ScrollsAcross?.Invoke(_startX, _startY) == true)
            {
                // Up or down: the page; across, what scrolls that way. From where the finger is
                // now, so the slop is not a jump.
                _phase = Phase.Scrolling;
                (_lockX, _lockY) = (!across, across);
                (_lastX, _lastY) = (x, y);
                return;
            }
            // Across: what it started on is pressed there and dragged.
            _phase = Phase.Dragging;
            Emit(WindowEventKind.MouseMove, _startX, _startY, MouseButton.Left);
            Emit(WindowEventKind.MouseDown, _startX, _startY, MouseButton.Left);
        }
        if (_phase == Phase.Scrolling) Scroll(x, y, x - _lastX, y - _lastY);
        else Emit(WindowEventKind.MouseMove, x, y, MouseButton.Left);
        (_lastX, _lastY, _lastTime) = (x, y, time);
    }

    /// <summary>The finger lifted at <paramref name="x"/>, <paramref name="y"/>.</summary>
    public void Ended(float x, float y, double time)
    {
        switch (_phase)
        {
            case Phase.Pending:
                // A tap: pressed and let go where it landed.
                Emit(WindowEventKind.MouseMove, _startX, _startY, MouseButton.Left);
                Emit(WindowEventKind.MouseDown, _startX, _startY, MouseButton.Left);
                Emit(WindowEventKind.MouseUp, _startX, _startY, MouseButton.Left);
                break;
            case Phase.Scrolling:
                Moved(x, y, time);
                // Scrolling on: the page keeps the finger's speed, and slows.
                _velocity.Add(x, y, time);
                var (vx, vy) = _velocity.Velocity();
                _momentum.Start(_lockX ? 0f : vx, _lockY ? 0f : vy, time, x, y);
                break;
            case Phase.Dragging:
                Emit(WindowEventKind.MouseMove, x, y, MouseButton.Left);
                Emit(WindowEventKind.MouseUp, x, y, MouseButton.Left);
                break;
        }
        _phase = Phase.None;
    }

    /// <summary>
    /// The system took the touch (a gesture of its own, a call coming in):
    /// what was pressed is let go where it was, and nothing else happens.
    /// </summary>
    public void Cancelled()
    {
        if (_phase == Phase.Dragging) Emit(WindowEventKind.MouseUp, _lastX, _lastY, MouseButton.Left);
        _phase = Phase.None;
        _momentum.Stop();
    }

    /// <summary>
    /// A display refresh at <paramref name="time"/>: a held finger becomes a
    /// right click once it has been held long enough, and a fling scrolls on.
    /// </summary>
    public void Tick(double time)
    {
        if (_phase == Phase.Pending && time - _startTime >= HoldTime)
        {
            _phase = Phase.Held;
            Emit(WindowEventKind.MouseMove, _startX, _startY, MouseButton.Right);
            Emit(WindowEventKind.MouseDown, _startX, _startY, MouseButton.Right);
            Emit(WindowEventKind.MouseUp, _startX, _startY, MouseButton.Right);
        }
        if (_momentum.Step(time, out float dx, out float dy, out float x, out float y)) Scroll(x, y, dx, dy);
    }

    // The page follows the finger: a finger moving up moves the content up, as a wheel turned down does.
    private void Scroll(float x, float y, float fingerDx, float fingerDy)
    {
        if (_lockX) fingerDx = 0f;
        if (_lockY) fingerDy = 0f;
        if (fingerDx == 0f && fingerDy == 0f) return;
        _emit(WindowEvent.Wheel(x, y, -fingerDx / Notch, fingerDy / Notch, pointer: _kind));
    }

    private void Emit(WindowEventKind kind, float x, float y, MouseButton button) =>
        _emit(WindowEvent.Mouse(kind, x, y, button, pointer: _kind));
}

/// <summary>
/// The finger's speed as it lifts, from its last few positions: the last
/// tenth of a second, so a finger that stopped before lifting flings nothing.
/// </summary>
internal sealed class VelocityTracker
{
    private const double Window = 0.1;
    private const int Size = 8;
    private readonly float[] _x = new float[Size], _y = new float[Size];
    private readonly double[] _t = new double[Size];
    private int _count, _next;

    public void Clear() => (_count, _next) = (0, 0);

    public void Add(float x, float y, double t)
    {
        (_x[_next], _y[_next], _t[_next]) = (x, y, t);
        _next = (_next + 1) % Size;
        _count = Math.Min(_count + 1, Size);
    }

    /// <summary>Points per second, across and down; zero without two samples inside the window.</summary>
    public (float X, float Y) Velocity()
    {
        if (_count < 2) return (0f, 0f);
        int last = (_next - 1 + Size) % Size, first = last;
        for (int i = 2; i <= _count; i++)
        {
            int s = (_next - i + Size * 2) % Size;
            if (_t[last] - _t[s] > Window) break;
            first = s;
        }
        double dt = _t[last] - _t[first];
        return dt <= 1e-4 ? (0f, 0f) : ((float)((_x[last] - _x[first]) / dt), (float)((_y[last] - _y[first]) / dt));
    }
}

/// <summary>
/// A fling: the page goes on at the finger's speed and slows as UIScrollView's
/// normal deceleration does, to 0.998 of its speed each millisecond, until it
/// is slower than a few points a second.
/// </summary>
internal sealed class Momentum
{
    /// <summary>UIScrollView.DecelerationRate.normal: the speed kept per millisecond.</summary>
    public const double Rate = 0.998;

    /// <summary>Slower than this, in points a second, a fling has stopped; one slower than <see cref="MinStart"/> never starts.</summary>
    public const float MinSpeed = 8f, MinStart = 50f;

    private float _vx, _vy, _x, _y;
    private double _time;

    public bool IsMoving { get; private set; }

    public void Start(float vx, float vy, double time, float x, float y)
    {
        IsMoving = MathF.Sqrt(vx * vx + vy * vy) >= MinStart;
        (_vx, _vy, _time, _x, _y) = (vx, vy, time, x, y);
    }

    public void Stop() => IsMoving = false;

    /// <summary>How far the finger would have moved since the last step: the distance the speed covers as it decays.</summary>
    public bool Step(double time, out float dx, out float dy, out float x, out float y)
    {
        (dx, dy, x, y) = (0f, 0f, _x, _y);
        if (!IsMoving || time <= _time) return false;
        double ms = (time - _time) * 1000.0;
        // Distance under exponential decay: v · (1 − rᵗ) / −ln r, with v per ms.
        double k = -Math.Log(Rate);
        double keep = Math.Pow(Rate, ms);
        double travel = (1.0 - keep) / k / 1000.0;   // seconds' worth of the starting speed
        dx = (float)(_vx * travel);
        dy = (float)(_vy * travel);
        (_vx, _vy, _time) = ((float)(_vx * keep), (float)(_vy * keep), time);
        if (MathF.Sqrt(_vx * _vx + _vy * _vy) < MinSpeed) IsMoving = false;
        return dx != 0f || dy != 0f;
    }
}
