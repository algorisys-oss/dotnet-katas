using Katas.Core.Models;

namespace Katas.Core.Services;

public interface ILearnCatalog
{
    IReadOnlyList<LearnPhase> Phases { get; }
    IReadOnlyList<LearnKata> All { get; }

    LearnKata? GetById(string id);
    LearnPhase? GetPhase(int number);
    LearnKata? Next(LearnKata kata);
    LearnKata? Previous(LearnKata kata);
    IReadOnlyList<LearnKata> Search(string? term);
    IReadOnlyList<string> AllTags();

    void Reload();
}
