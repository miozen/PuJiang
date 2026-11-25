namespace PuJiang.V1.Application;

public sealed record SearchLocation(Guid GenealogyId, Guid LineageId, Guid PersonId, Guid PlacementId,
    Guid? SpouseId, Guid? UnionId, string Label, string Evidence)
{
    public override string ToString() => Label;
}
public interface ISearchLocationStore
{
    Task<IReadOnlyList<SearchLocation>> SearchAsync(Guid genealogyId, Guid lineageId, string query, CancellationToken cancellationToken);
}
public sealed class SearchLocationApplication(ISearchLocationStore store)
{
    public Task<IReadOnlyList<SearchLocation>> SearchAsync(Guid genealogyId, Guid lineageId, string query, CancellationToken ct = default)
        => store.SearchAsync(genealogyId, lineageId, query.Trim(), ct);
}
