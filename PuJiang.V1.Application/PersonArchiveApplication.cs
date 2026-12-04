namespace PuJiang.V1.Application;

// Archive text preserves user input; names use a separate atomic operation shared with the person profile.
public static class PersonArchiveFields
{
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        "recorded_surname", "genealogy_name", "common_name", "courtesy_name", "art_name", "taboo_name", "posthumous_name", "childhood_name", "other_aliases", "generation_order",
        "birth_time", "birth_place", "birth_description", "education", "occupation", "resume", "biography",
        "death_time", "burial_place", "burial_description", "biography_summary", "lineage_note", "end_note", "portrait"
    };
    public static bool IsAllowed(string key) => key is not null && All.Contains(key);
    public static bool IsNameField(string key) => key is "recorded_surname" or "genealogy_name" or "common_name";
    public static bool IsValidValue(string key, string value) => value is not null;
}
public sealed record PersonArchiveField(string Key, string Value, long Revision, bool LegacyAliasesMerged = false);
public sealed record UpdatePersonArchiveField(Guid OperationId, Guid GenealogyId, Guid LineageId, Guid PersonId, Guid PlacementId, string Key, string Value, long ExpectedRevision);
public sealed record UpdatePersonName(Guid OperationId, Guid GenealogyId, Guid LineageId, Guid PersonId, Guid PlacementId, string Surname, string GenealogyName, string ExpectedName, long SurnameRevision, long GenealogyNameRevision);
public sealed record UpdatePersonAliases(Guid OperationId, Guid GenealogyId, Guid LineageId, Guid PersonId, Guid PlacementId, string Value, long ExpectedRevision, bool ExpectedMerged, IReadOnlyDictionary<string,long> LegacyRevisions);
public interface IPersonArchiveStore
{
    Task<IReadOnlyList<PersonArchiveField>> ReadAsync(Guid genealogy, Guid lineage, Guid person, Guid placement, CancellationToken ct);
    Task UpdateAsync(UpdatePersonArchiveField command, CancellationToken ct);
    Task UpdateNameAsync(UpdatePersonName command, CancellationToken ct);
    Task UpdateAliasesAsync(UpdatePersonAliases command, CancellationToken ct);
    Task<bool> HasReceiptAsync(Guid operationId, CancellationToken ct);
}
public sealed class PersonArchiveApplication(IPersonArchiveStore store)
{
    public Task<IReadOnlyList<PersonArchiveField>> ReadAsync(Guid g, Guid l, Guid person, Guid placement, CancellationToken ct = default) => store.ReadAsync(g, l, person, placement, ct);
    public Task<bool> HasReceiptAsync(Guid id, CancellationToken ct = default) => store.HasReceiptAsync(id, ct);
    public Task UpdateAliasesAsync(UpdatePersonAliases command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.OperationId == Guid.Empty || command.GenealogyId == Guid.Empty || command.LineageId == Guid.Empty || command.PersonId == Guid.Empty || command.PlacementId == Guid.Empty || command.Value is null || command.ExpectedRevision < 0 || command.LegacyRevisions is null) throw new ArgumentException("别名或目标身份无效。");
        return store.UpdateAliasesAsync(command, ct);
    }
    public Task UpdateNameAsync(UpdatePersonName command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.OperationId == Guid.Empty || command.GenealogyId == Guid.Empty || command.LineageId == Guid.Empty || command.PersonId == Guid.Empty || command.PlacementId == Guid.Empty || command.Surname is null || command.GenealogyName is null || command.ExpectedName is null || string.IsNullOrWhiteSpace(command.Surname + command.GenealogyName) || command.SurnameRevision < 0 || command.GenealogyNameRevision < 0) throw new ArgumentException("姓名或目标身份无效。");
        return store.UpdateNameAsync(command, ct);
    }
    public Task UpdateAsync(UpdatePersonArchiveField command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.OperationId == Guid.Empty || command.GenealogyId == Guid.Empty || command.LineageId == Guid.Empty || command.PersonId == Guid.Empty || command.PlacementId == Guid.Empty || !PersonArchiveFields.IsAllowed(command.Key) || !PersonArchiveFields.IsValidValue(command.Key, command.Value) || command.ExpectedRevision < 0)
            throw new ArgumentException("人物档案内容或身份无效。");
        if (PersonArchiveFields.IsNameField(command.Key)) throw new ArgumentException("姓名须通过统一姓名操作保存。");
        return store.UpdateAsync(command, ct);
    }
}
