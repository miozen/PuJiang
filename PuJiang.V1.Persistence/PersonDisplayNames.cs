using Microsoft.EntityFrameworkCore;

namespace PuJiang.V1.Persistence;

internal static class PersonDisplayNames
{
    public static async Task<Dictionary<Guid, (string Surname, string Name)>> ReadAsync(V1Context db, Guid lineage, CancellationToken ct)
    {
        var fields = await db.PersonArchiveEntries.AsNoTracking()
            .Where(x => x.LineageId == lineage && (x.Key == "recorded_surname" || x.Key == "genealogy_name"))
            .ToListAsync(ct);
        return fields.GroupBy(x => x.PersonId).Where(g => g.Any(x => x.Key == "recorded_surname") && g.Any(x => x.Key == "genealogy_name"))
            .ToDictionary(g => g.Key, g => (g.Single(x => x.Key == "recorded_surname").Value, g.Single(x => x.Key == "genealogy_name").Value));
    }

    public static string? GenealogyName(Dictionary<Guid, (string Surname, string Name)> names, Guid person, string fullName) =>
        names.TryGetValue(person, out var parts) && parts.Surname + parts.Name == fullName ? parts.Name : null;
}
