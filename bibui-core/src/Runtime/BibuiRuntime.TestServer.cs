using System.Numerics;
using Bibui.Core.TextEdit;

namespace Bibui.Core.Runtime;

/// <summary>
/// What <see cref="BibuiTestServer"/> reads and does by a box's name, over the tree
/// <see cref="Root"/> keeps linked between frames. bib-agent's window tests still drive
/// the old server while its agents reach the app through a test port
/// (<c>Bibui.Automation</c>); this goes when those tests move to the port.
/// </summary>
public sealed partial class BibuiRuntime
{
    /// <summary>The tree the last frame laid out and painted: the one node built at the top, or the root.</summary>
    internal UiNode LastTree => _root.FirstChild is { } only && only == _root.LastChild ? only : _root;

    /// <summary>
    /// The node named <paramref name="id"/> in the tree the last frame laid out and
    /// painted, or null. Read it between frames, on the loop's thread: the next build
    /// resets and reuses the nodes.
    /// </summary>
    public UiNode? FindById(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Find(_root, id);

        static UiNode? Find(UiNode node, string id)
        {
            if (node.Id == id) return node;
            for (UiNode? c = node.FirstChild; c is not null; c = c.Next == c ? null : c.Next)
                if (Find(c, id) is { } found) return found;
            return null;
        }
    }

    /// <summary>
    /// Clicks the box named <paramref name="id"/>: a press and a release at its centre,
    /// as drawn, through the queue a real pointer uses, addressed to that box alone.
    /// Queued for the next frame. False, and nothing queued, when no box that claims a
    /// press carries the name or it has never been laid out.
    /// </summary>
    public bool DispatchClick(string id)
    {
        if (FindById(id) is not Box box || box.Claims is InteractionKinds.None or InteractionKinds.Disabled) return false;
        if (box.Extent.X <= 0f || box.Extent.Y <= 0f) return false;

        var centre = box.Rect + box.Extent / 2f;
        if (_pointerTransforms is not null && _pointerTransforms.TryGetValue(id, out var drawn))
            centre = Vector2.Transform(centre, drawn.World);
        ProcessEvents(new[]
        {
            new BibUiEvent { Kind = BibUiEventKind.MouseDown, Button = MouseButton.Left, X = centre.X, Y = centre.Y, TargetId = id },
            new BibUiEvent { Kind = BibUiEventKind.MouseUp,   Button = MouseButton.Left, X = centre.X, Y = centre.Y, TargetId = id },
        });
        return true;
    }
}
