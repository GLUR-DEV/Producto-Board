namespace TaskBoard.Core;

/// <summary>Placing cards and daily tasks by hand.</summary>
public sealed partial class BoardStore
{
    /// <summary>
    /// Puts a card just before another one, or at the end when <paramref name="before"/> is null, as near as its priority
    /// allows. When that other card has gone meanwhile, the card finds its own place.
    /// </summary>
    /// <param name="column">Also moves it to this column.</param>
    /// <returns>False when nothing changed.</returns>
    public bool PlaceCard(Guid id, Guid? before, bool daily = false, CardStatus? column = null, DateOnly today = default)
    {
        bool changed = false;
        Commit(() =>
        {
            if (FindLive(id, daily) is not { } card) return false;
            if (column is { } status && status != card.Status)
            {
                ChangeStatus(card, status, today);
                changed = true;
            }
            var others = Shown(card, daily);
            int from = others.IndexOf(card);
            others.RemoveAt(from);
            int at = before is null ? others.Count : others.FindIndex(c => c.Id == before);
            if (at >= 0) changed |= PlaceAt(card, others, from, at, daily, force: changed);
            if (changed) card.Seq = ++_seq;
            return changed;
        });
        return changed;
    }

    /// <summary>One place up or down. False at either end of its priority, or of DONE.</summary>
    public bool MoveCard(Guid id, bool up, bool daily = false)
    {
        bool changed = false;
        Commit(() =>
        {
            if (FindLive(id, daily) is not { } card) return false;
            var others = Shown(card, daily);
            int from = others.IndexOf(card);
            others.RemoveAt(from);
            return changed = PlaceAt(card, others, from, from + (up ? -1 : 1), daily, force: false);
        });
        return changed;
    }

    private List<CardRecord> Shown(CardRecord card, bool daily) =>
        (daily ? SortRules.Daily(_doc.DailyTasks) : SortRules.Column(_doc.Cards, card.Status)).ToList();

    private bool PlaceAt(CardRecord card, List<CardRecord> others, int from, int at, bool daily, bool force)
    {
        bool free = !daily && card.Status == CardStatus.Done;
        at = SortRules.Allowed(others.Select(c => c.Priority).ToList(), card.Priority, at, free);
        if (at == from && !force) return false;
        card.Place = null;
        others.Insert(at, card);
        // The whole group is fixed as it is shown now, so the other cards do not move along later
        Number(free ? others : others.FindAll(c => c.Priority == card.Priority), daily);
        return true;
    }

    /// <summary>Gives each card without a place one between its neighbours. The others keep theirs, so few cards have to sync.</summary>
    private void Number(List<CardRecord> cards, bool daily)
    {
        var orders = cards.Select(c => SortRules.IsPlaced(c, daily) ? c.Place!.Order : (double?)null).ToList();
        for (int i = 0; i < orders.Count; i++)
        {
            if (orders[i] is not null) continue;
            int end = i;
            while (end < orders.Count && orders[end] is null) end++;
            double? low = i > 0 ? orders[i - 1] : null, high = end < orders.Count ? orders[end] : null;
            int count = end - i;
            for (int n = 0; n < count; n++)
                orders[i + n] = low is null ? (high ?? count + 1) - count + n
                    : high is null ? low + n + 1 : low + (high - low) * (n + 1) / (count + 1);
            i = end;
        }
        bool room = true;
        for (int i = 1; i < orders.Count; i++) room &= orders[i] > orders[i - 1];
        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            var place = new CardPlace(card.Status, card.Priority, card.DueDate, room ? orders[i]!.Value : i + 1);
            if (SortRules.IsPlaced(card, daily) && card.Place!.Order == place.Order) continue;
            SetPlace(card, place);
            card.Seq = ++_seq;
        }
    }

    private void SetPlace(CardRecord card, CardPlace? place)
    {
        card.Place = place;
        card.Stamps["place"] = _clock.Next();
    }

    /// <summary>After a change to the card: a place that no longer counts must not come back when the change is undone.</summary>
    private void DropOldPlace(CardRecord card, bool daily)
    {
        if (card.Place is not null && !SortRules.IsPlaced(card, daily)) SetPlace(card, null);
    }

    private void ChangeStatus(CardRecord card, CardStatus status, DateOnly today)
    {
        card.Status = status;
        card.CompletedDate = status == CardStatus.Done ? today : null;
        card.Stamps["status"] = _clock.Next();
        DropOldPlace(card, daily: false);
    }
}
