using static System.FormattableString;

namespace AgentFlowCode.Web.Services.RunView;

/// <summary>SVG paths of the run canvas edges, from the right side of a card to the left side of the next.</summary>
public static class RunEdgePath
{
    private const double Stub = 20;
    private const double Radius = 8;

    /// <summary>A horizontal Bézier curve.</summary>
    public static string Forward(double sx, double sy, double tx, double ty)
    {
        var distance = tx - sx;
        var pull = distance >= 0 ? distance / 2 : 6.25 * Math.Sqrt(-distance);
        return Invariant($"M{sx:0.#} {sy:0.#}C{sx + pull:0.#} {sy:0.#} {tx - pull:0.#} {ty:0.#} {tx:0.#} {ty:0.#}");
    }

    public const double Clearance = 22;

    /// <summary>True when the curve of <see cref="Forward"/> runs through a card.</summary>
    public static bool Passes(double sx, double sy, double tx, double ty, double x, double y, double width, double height)
    {
        for (var i = 1; i < 24; i++)
        {
            var t = i / 24.0;
            var u = 1 - t;
            var middle = (sx + tx) / 2;
            var px = (u * u * u * sx) + (3 * u * u * t * middle) + (3 * u * t * t * middle) + (t * t * t * tx);
            var py = (((u * u * u) + (3 * u * u * t)) * sy) + (((3 * u * t * t) + (t * t * t)) * ty);
            if (px > x && px < x + width && py > y - 4 && py < y + height + 4)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A way on that passes under the cards between: a level run at <paramref name="bottom"/>.</summary>
    public static string Below(double sx, double sy, double tx, double ty, double bottom)
    {
        var left = sx + Stub;
        var right = tx - Stub;
        return Invariant($"M{sx:0.#} {sy:0.#}H{left - Radius:0.#}Q{left:0.#} {sy:0.#} {left:0.#} {sy + Radius:0.#}")
            + Invariant($"V{bottom - Radius:0.#}Q{left:0.#} {bottom:0.#} {left + Radius:0.#} {bottom:0.#}H{right - Radius:0.#}")
            + Invariant($"Q{right:0.#} {bottom:0.#} {right:0.#} {bottom - Radius:0.#}V{ty + Radius:0.#}Q{right:0.#} {ty:0.#} {right + Radius:0.#} {ty:0.#}H{tx:0.#}");
    }

    /// <summary>A loop back to an earlier card: rounded corners and a level run at <paramref name="top"/>.</summary>
    public static string Loop(double sx, double sy, double tx, double ty, double top)
    {
        var right = sx + Stub;
        var left = tx - Stub;
        return Invariant($"M{sx:0.#} {sy:0.#}H{right - Radius:0.#}Q{right:0.#} {sy:0.#} {right:0.#} {sy - Radius:0.#}")
            + Invariant($"V{top + Radius:0.#}Q{right:0.#} {top:0.#} {right - Radius:0.#} {top:0.#}H{left + Radius:0.#}")
            + Invariant($"Q{left:0.#} {top:0.#} {left:0.#} {top + Radius:0.#}V{ty - Radius:0.#}Q{left:0.#} {ty:0.#} {left + Radius:0.#} {ty:0.#}H{tx:0.#}");
    }
}
