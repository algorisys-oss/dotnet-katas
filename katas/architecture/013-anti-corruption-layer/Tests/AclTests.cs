using Solution;
using Xunit;

namespace Tests;

public class AclTests
{
    private static LegacyCustomerRecord SampleLegacy() => new()
    {
        CUST_ID = "C001",
        FNAME = "Priya",
        LNAME = "Sharma",
        DT_OF_BIRTH = "15-08-1990",
        STATUS_CD = 1,
        ADDR_LN1 = "Apt 401",
        ADDR_LN2 = "MG Road",
        CITY = "Mumbai",
        ST = "MH",
        PIN = "400001",
        BAL_AMT = 12500.50m
    };

    [Fact]
    public void Translate_legacy_to_modern_combines_first_and_last_name()
    {
        var acl = new CustomerAcl();
        var modern = acl.Translate(SampleLegacy());

        Assert.Equal("Priya Sharma", modern.FullName);
        Assert.Equal("C001", modern.Id);
    }

    [Fact]
    public void Translate_parses_date_format_correctly()
    {
        var acl = new CustomerAcl();
        var modern = acl.Translate(SampleLegacy());

        Assert.Equal(new DateOnly(1990, 8, 15), modern.DateOfBirth);
    }

    [Fact]
    public void Translate_maps_status_code_to_named_status()
    {
        var acl = new CustomerAcl();

        var l1 = SampleLegacy(); l1.STATUS_CD = 1;
        var l2 = SampleLegacy(); l2.STATUS_CD = 2;
        var l3 = SampleLegacy(); l3.STATUS_CD = 3;

        Assert.Equal(CustomerStatus.Active, acl.Translate(l1).Status);
        Assert.Equal(CustomerStatus.Frozen, acl.Translate(l2).Status);
        Assert.Equal(CustomerStatus.Closed, acl.Translate(l3).Status);
    }

    [Fact]
    public void Translate_unknown_status_throws()
    {
        var acl = new CustomerAcl();
        var bad = SampleLegacy(); bad.STATUS_CD = 99;
        Assert.Throws<InvalidOperationException>(() => acl.Translate(bad));
    }

    [Fact]
    public void Roundtrip_preserves_data()
    {
        var acl = new CustomerAcl();
        var original = SampleLegacy();

        var modern = acl.Translate(original);
        var back = acl.TranslateBack(modern);

        Assert.Equal(original.CUST_ID, back.CUST_ID);
        Assert.Equal(original.FNAME, back.FNAME);
        Assert.Equal(original.LNAME, back.LNAME);
        Assert.Equal(original.STATUS_CD, back.STATUS_CD);
        Assert.Equal(original.BAL_AMT, back.BAL_AMT);
        Assert.Equal(original.PIN, back.PIN);
    }

    [Fact]
    public void Modern_address_is_a_value_object_with_clean_field_names()
    {
        var acl = new CustomerAcl();
        var modern = acl.Translate(SampleLegacy());

        Assert.Equal("Mumbai", modern.Address.City);
        Assert.Equal("MH", modern.Address.State);
        Assert.Equal("400001", modern.Address.PostalCode);
    }
}

