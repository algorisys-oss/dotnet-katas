namespace Solution;

public sealed record User(int Id, string Email, bool Active);

public static class LinqLookups
{
    // FirstOrDefault — returns first match (or default). Stops scanning on first hit.
    public static User? FirstActiveByEmail(IEnumerable<User> users, string email) =>
        users.FirstOrDefault(u => u.Active && u.Email == email);

    // SingleOrDefault — asserts there is at most ONE match. Throws if more than one.
    // Use when you expect uniqueness (e.g., primary-key lookup) and want the
    // assertion that the source actually held that invariant.
    public static User? SingleActiveByEmail(IEnumerable<User> users, string email) =>
        users.SingleOrDefault(u => u.Active && u.Email == email);

    // First — returns first match. Throws if zero matches. Use when "no match"
    // is itself a bug (precondition: we know it exists).
    public static User FirstByEmail(IEnumerable<User> users, string email) =>
        users.First(u => u.Email == email);

    // Single — exactly one match required. Throws on zero AND on more than one.
    public static User SingleByEmail(IEnumerable<User> users, string email) =>
        users.Single(u => u.Email == email);
}
