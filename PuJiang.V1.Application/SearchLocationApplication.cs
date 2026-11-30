namespace PuJiang.V1.Application;

public sealed record SearchLocation(Guid GenealogyId, Guid LineageId, Guid PersonId, Guid PlacementId,
    Guid? SpouseId, Guid? UnionId, string Label, string Evidence)
{
    public override string ToString() => Label;
}
public interface ISearchLocationStore
{
    Task<IReadOnlyList<SearchLocation>> SearchAsync(Guid genealogyId, Guid lineageId, string query, CancellationToken cancellationToken);
    Task<IReadOnlyList<SearchLocation>> SearchPlacementsAsync(Guid genealogyId, Guid lineageId, string? query, CancellationToken cancellationToken)
        => throw new NotSupportedException("此存储不支持挂接目标位置查询。");
    Task<IReadOnlyList<SearchLocation>> SearchAttachCandidatesAsync(Guid genealogyId, Guid lineageId, Guid sourcePersonId, string operation, string? query, CancellationToken cancellationToken)
        => operation is "tiao" or "succession" ? throw new NotSupportedException("此存储不支持排除生父的候选筛选。") : SearchPlacementsAsync(genealogyId, lineageId, query, cancellationToken);
}
public sealed class SearchLocationApplication(ISearchLocationStore store)
{
    public Task<IReadOnlyList<SearchLocation>> SearchAsync(Guid genealogyId, Guid lineageId, string query, CancellationToken ct = default)
        => store.SearchAsync(genealogyId, lineageId, query.Trim(), ct);
    public Task<IReadOnlyList<SearchLocation>> SearchPlacementsAsync(Guid genealogyId, Guid lineageId, string? query, CancellationToken ct = default)
        => store.SearchPlacementsAsync(genealogyId, lineageId, query?.Trim(), ct);
    public Task<IReadOnlyList<SearchLocation>> SearchAttachCandidatesAsync(Guid genealogyId, Guid lineageId, Guid sourcePersonId, string operation, string? query, CancellationToken ct = default)
        => store.SearchAttachCandidatesAsync(genealogyId, lineageId, sourcePersonId, operation, query?.Trim(), ct);
}
