using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Solution;
using Xunit;

namespace Tests;

public class SeatBookingTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly DbContextOptions<BookingDb> _opts;

    public SeatBookingTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();
        _opts = new DbContextOptionsBuilder<BookingDb>().UseSqlite(_conn).Options;
        using var db = new BookingDb(_opts);
        db.Database.EnsureCreated();
        db.Seats.Add(new Seat { ShowId = 1 });
        db.SaveChanges();
    }

    public void Dispose() => _conn.Dispose();

    [Fact]
    public void Atomic_booking_succeeds_once()
    {
        using var db = new BookingDb(_opts);
        var svc = new BookingService(db);
        Assert.True(svc.BookAtomic(showId: 1, userId: "alice"));
        Assert.False(svc.BookAtomic(showId: 1, userId: "bob"));

        using var verify = new BookingDb(_opts);
        var seat = verify.Seats.Single(s => s.ShowId == 1);
        Assert.True(seat.Booked);
        Assert.Equal("alice", seat.BookedBy);
    }

    [Fact]
    public void Atomic_booking_returns_false_when_no_seats()
    {
        using var db = new BookingDb(_opts);
        Assert.True(new BookingService(db).BookAtomic(1, "alice"));

        using var db2 = new BookingDb(_opts);
        Assert.False(new BookingService(db2).BookAtomic(1, "bob"));
    }

    [Fact]
    public void Naive_booking_works_when_uncontended()
    {
        using var db = new BookingDb(_opts);
        Assert.True(new BookingService(db).BookNaive(1, "carol"));
    }
}
