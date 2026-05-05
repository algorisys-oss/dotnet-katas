namespace Solution;

// Encapsulation — internal state stays internal, validated through methods.
public class BankAccount
{
    private decimal _balance;     // private field, not exposed directly

    public string Owner { get; }
    public decimal Balance => _balance;

    public BankAccount(string owner, decimal opening)
    {
        if (opening < 0) throw new ArgumentException("Opening balance cannot be negative");
        Owner = owner;
        _balance = opening;
    }

    public void Deposit(decimal amount)
    {
        if (amount <= 0) throw new ArgumentException("Deposit must be positive");
        _balance += amount;
    }

    public bool TryWithdraw(decimal amount)
    {
        if (amount <= 0) throw new ArgumentException("Withdraw must be positive");
        if (amount > _balance) return false;
        _balance -= amount;
        return true;
    }
}

// Inheritance — base behaviour reused, derived adds specifics.
public abstract class Employee
{
    public string Name { get; }
    public decimal BaseSalary { get; }

    protected Employee(string name, decimal baseSalary)
    {
        Name = name;
        BaseSalary = baseSalary;
    }

    public abstract decimal CalculateMonthlyPay();   // each subclass must implement
    public virtual string Designation() => "Employee";   // overridable
}

public class FullTimeEmployee : Employee
{
    public FullTimeEmployee(string name, decimal baseSalary) : base(name, baseSalary) { }
    public override decimal CalculateMonthlyPay() => BaseSalary;
    public override string Designation() => "Full-Time";
}

public class Contractor : Employee
{
    public int HoursWorked { get; set; }
    public decimal HourlyRate { get; }

    public Contractor(string name, decimal hourlyRate)
        : base(name, 0)
    {
        HourlyRate = hourlyRate;
    }

    public override decimal CalculateMonthlyPay() => HoursWorked * HourlyRate;
    public override string Designation() => "Contractor";
}

// Polymorphism — call the same method on different types, dispatch picks the right one.
public static class Payroll
{
    public static decimal TotalPay(IEnumerable<Employee> staff) =>
        staff.Sum(e => e.CalculateMonthlyPay());
}

// Abstraction via interface — capability without inheritance.
public interface IPaymentMethod
{
    bool Charge(decimal amount);
}

public class UpiPayment : IPaymentMethod
{
    public string VpaId { get; }
    public UpiPayment(string vpaId) => VpaId = vpaId;
    public bool Charge(decimal amount) => amount > 0;     // pretend gateway call
}

public class CardPayment : IPaymentMethod
{
    public string Last4 { get; }
    public CardPayment(string last4) => Last4 = last4;
    public bool Charge(decimal amount) => amount > 0;
}

// Inheritance vs Interface — pick interface when types are unrelated but share a capability.
public class Order
{
    public bool Pay(decimal total, IPaymentMethod method) => method.Charge(total);
}
