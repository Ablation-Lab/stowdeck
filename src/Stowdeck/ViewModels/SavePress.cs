using Stowdeck.Models;
using Stowdeck.Services;

namespace Stowdeck.ViewModels;

/// <summary>
/// The Save button of the Save box, without the box, so it can be tested. Once it's pressed there will be exactly one snapshot with
/// everything that was ticked: in the order of the tabs, or in the order of the list when that fails, takes too long or the box is closed
/// by something that doesn't ask (the app exiting). Only used on the UI thread.
/// </summary>
/// <param name="inOrder">Puts what's ticked in the order it's saved in.</param>
/// <param name="limit">It has a shorter limit of its own (see <see cref="TabOrder"/>). This one is for when that isn't kept.</param>
internal sealed class SavePress(Func<List<SaveCandidate>, Task<List<SaveCandidate>>> inOrder, Action<Exception> log, TimeSpan? limit = null)
{
    private readonly TimeSpan _limit = limit ?? TimeSpan.FromSeconds(3);
    private Snapshot? _asListed;

    /// <summary>It was pressed and the snapshot isn't there yet: the box has to stay.</summary>
    public bool Saving => _asListed != null && Result == null;
    /// <summary>What to save, once it's there. It never changes after that.</summary>
    public Snapshot? Result { get; private set; }

    /// <summary>False when it was pressed before.</summary>
    public async Task<bool> PressAsync(string name, string? note, List<SaveCandidate> picked)
    {
        if (_asListed != null) return false;
        var now = DateTimeOffset.Now;
        var asListed = _asListed = SnapshotSaving.Build(name, note, picked, now); // before any waiting, so whatever happens it's kept
        try
        {
            var order = inOrder(picked);
            await order.WaitAsync(_limit);
            Result ??= SnapshotSaving.Build(name, note, await order, now);
        }
        catch (Exception ex) { log(ex); }
        Result ??= asListed;
        return true;
    }

    /// <summary>The box has gone. If it was still saving, it's saved as it was listed.</summary>
    public void Closed() => Result ??= _asListed;
}
