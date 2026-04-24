using Katas.Core.Models;

namespace Katas.Core.Services;

public interface IKataCatalog
{
    IReadOnlyList<Kata> All { get; }
    Kata? GetById(string id);
    IReadOnlyList<Kata> Query(KataFilter filter);
    IReadOnlyList<string> AllCompanies();
    IReadOnlyList<string> AllTags();
    void Reload();
}
