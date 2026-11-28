namespace PuJiang.V1.Application;

public sealed record TiaoPreview(string ChildName, string FatherName, IReadOnlyList<MotherCandidate> Mothers, int Descendants, string Evidence, Guid CarrierPlacementId = default);
public sealed record CreateTiao(Guid OperationId, Guid GenealogyId, Guid LineageId, Guid ChildId, Guid SourcePlacementId, Guid FatherPlacementId, IReadOnlyList<Guid> MotherIds, string Evidence);
public sealed record TiaoCreated(Guid RelationId, Guid PlacementId, bool Replayed);
public sealed record TiaoInfo(Guid RelationId, Guid ChildId, Guid SourcePlacementId, Guid PlacementId, Guid FatherId, Guid FatherPlacementId, IReadOnlyList<MotherCandidate> Candidates, IReadOnlyList<Guid> MotherIds, string Evidence, string? BirthFatherName = null);
public sealed record SetTiaoMothers(Guid OperationId, Guid GenealogyId, Guid LineageId, Guid RelationId, IReadOnlyList<Guid> MotherIds, string Evidence);
public interface ITiaoStore
{
    Task<TiaoPreview> PreviewAsync(Guid genealogyId, Guid lineageId, Guid childId, Guid sourcePlacementId, Guid fatherPlacementId, CancellationToken ct);
    Task<TiaoCreated> CreateAsync(CreateTiao command, CancellationToken ct);
    Task<TiaoInfo?> ReadAsync(Guid genealogyId, Guid lineageId, Guid placementId, CancellationToken ct);
    Task SetMothersAsync(SetTiaoMothers command, CancellationToken ct);
    Task<bool> HasReceiptAsync(Guid operationId, CancellationToken ct);
}
public sealed class TiaoApplication(ITiaoStore store)
{
    public Task<TiaoPreview> PreviewAsync(Guid g, Guid l, Guid child, Guid source, Guid father, CancellationToken ct = default) => store.PreviewAsync(g, l, child, source, father, ct);
    public Task<TiaoCreated> CreateAsync(CreateTiao command, CancellationToken ct = default) => store.CreateAsync(command, ct);
    public Task<TiaoInfo?> ReadAsync(Guid g, Guid l, Guid placement, CancellationToken ct = default) => store.ReadAsync(g, l, placement, ct);
    public Task SetMothersAsync(SetTiaoMothers command, CancellationToken ct = default) => store.SetMothersAsync(command, ct);
    public Task<bool> HasReceiptAsync(Guid operationId, CancellationToken ct = default) => store.HasReceiptAsync(operationId, ct);
}
