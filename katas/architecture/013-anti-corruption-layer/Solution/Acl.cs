namespace Solution;

// Legacy mainframe-style customer record. Cryptic field names, mixed concerns,
// non-standard types. We DO NOT want this shape leaking into our new code.
public class LegacyCustomerRecord
{
    public string CUST_ID { get; set; } = "";
    public string FNAME { get; set; } = "";
    public string LNAME { get; set; } = "";
    public string DT_OF_BIRTH { get; set; } = "";   // "DD-MM-YYYY"
    public int STATUS_CD { get; set; }              // 1=Active, 2=Frozen, 3=Closed
    public string ADDR_LN1 { get; set; } = "";
    public string ADDR_LN2 { get; set; } = "";
    public string CITY { get; set; } = "";
    public string ST { get; set; } = "";
    public string PIN { get; set; } = "";
    public decimal BAL_AMT { get; set; }
}

// Modern, clean domain model the rest of our service uses.
public sealed record CustomerStatus(string Code)
{
    public static readonly CustomerStatus Active = new("Active");
    public static readonly CustomerStatus Frozen = new("Frozen");
    public static readonly CustomerStatus Closed = new("Closed");
}

public sealed record Address(string Line1, string Line2, string City, string State, string PostalCode);

public sealed record Customer(
    string Id,
    string FullName,
    DateOnly DateOfBirth,
    CustomerStatus Status,
    Address Address,
    decimal Balance);

// The ANTI-CORRUPTION LAYER — the only place that knows the legacy shape.
// Translates between the two models in both directions.
public class CustomerAcl
{
    public Customer Translate(LegacyCustomerRecord legacy)
    {
        return new Customer(
            Id: legacy.CUST_ID,
            FullName: $"{legacy.FNAME.Trim()} {legacy.LNAME.Trim()}",
            DateOfBirth: ParseDate(legacy.DT_OF_BIRTH),
            Status: MapStatus(legacy.STATUS_CD),
            Address: new Address(
                Line1: legacy.ADDR_LN1.Trim(),
                Line2: legacy.ADDR_LN2.Trim(),
                City: legacy.CITY.Trim(),
                State: legacy.ST.Trim(),
                PostalCode: legacy.PIN.Trim()),
            Balance: legacy.BAL_AMT);
    }

    public LegacyCustomerRecord TranslateBack(Customer customer)
    {
        var (first, last) = SplitName(customer.FullName);
        return new LegacyCustomerRecord
        {
            CUST_ID = customer.Id,
            FNAME = first,
            LNAME = last,
            DT_OF_BIRTH = customer.DateOfBirth.ToString("dd-MM-yyyy"),
            STATUS_CD = MapStatusCode(customer.Status),
            ADDR_LN1 = customer.Address.Line1,
            ADDR_LN2 = customer.Address.Line2,
            CITY = customer.Address.City,
            ST = customer.Address.State,
            PIN = customer.Address.PostalCode,
            BAL_AMT = customer.Balance
        };
    }

    private static DateOnly ParseDate(string raw) =>
        DateOnly.ParseExact(raw, "dd-MM-yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private static CustomerStatus MapStatus(int code) => code switch
    {
        1 => CustomerStatus.Active,
        2 => CustomerStatus.Frozen,
        3 => CustomerStatus.Closed,
        _ => throw new InvalidOperationException($"Unknown legacy status code: {code}")
    };

    private static int MapStatusCode(CustomerStatus status) => status.Code switch
    {
        "Active" => 1,
        "Frozen" => 2,
        "Closed" => 3,
        _ => throw new InvalidOperationException($"Cannot map status {status.Code} back to legacy")
    };

    private static (string first, string last) SplitName(string full)
    {
        var parts = full.Trim().Split(' ', 2);
        return parts.Length == 2 ? (parts[0], parts[1]) : (parts[0], "");
    }
}
