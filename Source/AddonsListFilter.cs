using System.Collections.Generic;

namespace Collections;

internal sealed class AddonsListFilter
{
    private readonly HashSet<ulong> memberIds = new();

    internal ulong? Id { get; private set; }
    internal string Label { get; private set; } = "All";

    internal void Update(ulong? id, IReadOnlyList<WorkshopCollection> followed)
    {
        memberIds.Clear();
        Id = id == 0 ? 0 : null;
        Label = id == 0 ? "Mine" : "All";
        if (id == null)
            return;
        foreach (var collection in followed)
        {
            if (id != 0 && collection.Id != id)
                continue;
            foreach (var member in collection.Members)
                if (!member.IsCollection)
                    memberIds.Add(member.Id);
            if (id != 0)
            {
                Id = id;
                Label = collection.Title;
                break;
            }
        }
    }

    internal bool Includes(ulong publishedId) => Id switch
    {
        null => true,
        0 => !memberIds.Contains(publishedId),
        _ => publishedId != 0 && memberIds.Contains(publishedId)
    };
}
