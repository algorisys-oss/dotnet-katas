using Microsoft.EntityFrameworkCore;

namespace Solution;

public sealed class Seat
{
    public int Id { get; set; }
    public int ShowId { get; set; }
    public bool Booked { get; set; }
    public string? BookedBy { get; set; }
}

public sealed class BookingDb : DbContext
{
    public BookingDb(DbContextOptions<BookingDb> options) : base(options) { }
    public DbSet<Seat> Seats => Set<Seat>();
}

public sealed class SoldOutException : Exception { public SoldOutException() : base("sold out") { } }

public sealed class BookingService
{
    private readonly BookingDb _db;
    public BookingService(BookingDb db) => _db = db;

    // Atomic single statement — this is the preferred approach at any isolation level.
    // Returns true if the booking succeeded for this caller.
    public bool BookAtomic(int showId, string userId)
    {
        var affected = _db.Seats
            .Where(s => s.ShowId == showId && !s.Booked)
            .OrderBy(s => s.Id)
            .Take(1)
            .ExecuteUpdate(s => s
                .SetProperty(p => p.Booked, true)
                .SetProperty(p => p.BookedBy, userId));
        return affected == 1;
    }

    // Naive read-then-write — demonstrates the race. Only safe at Serializable / FOR UPDATE.
    public bool BookNaive(int showId, string userId)
    {
        var seat = _db.Seats.FirstOrDefault(s => s.ShowId == showId && !s.Booked);
        if (seat is null) return false;
        seat.Booked = true;
        seat.BookedBy = userId;
        _db.SaveChanges();
        return true;
    }
}
