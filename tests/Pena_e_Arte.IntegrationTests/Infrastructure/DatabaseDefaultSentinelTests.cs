using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// 22 Dec 2026: a yes/no or enum column with a database default loses a value without a word when EF's "not set" value
/// (the sentinel, normally the type's zero) differs from that default. Saving the zero then leaves the column out of the
/// INSERT and the database writes its default instead. That is how every "area" photo was stored as a reference photo.
/// The cure is <c>HasSentinel(the default)</c>. No connection is opened: this reads the model.
/// </summary>
public class DatabaseDefaultSentinelTests
{
    private const string UnusedConnectionString =
        "Server=127.0.0.1;Port=3306;Database=sentinel_model_check;User=root;Password=root;AllowPublicKeyRetrieval=true;SslMode=None;";

    [Fact]
    public void EveryEnumAndBoolWithADatabaseDefault_TreatsOnlyThatDefaultAsNotSet()
    {
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseTestMySql(UnusedConnectionString)
            .Options;
        using AppDbContext context = new(options, new CurrentTenantService());

        // The design-time model: the one used at run time doesn't have to keep what only migrations need.
        List<IProperty> withDefault = context.GetService<IDesignTimeModel>().Model.GetEntityTypes()
            .SelectMany(e => e.GetProperties())
            .Where(p => IsEnumOrBool(p.ClrType) && p.TryGetDefaultValue(out object? value) && value is not null)
            .ToList();

        withDefault.Should().Contain(p => p.Name == "Category" && p.DeclaringType.ClrType.Name == "AppointmentAttachment",
            "the check must see the column that went wrong");

        withDefault
            .Where(p => !Equals(AsModelValue(p, p.Sentinel), AsModelValue(p, p.GetDefaultValue())))
            .Select(p => $"{p.DeclaringType.ClrType.Name}.{p.Name}: default {p.GetDefaultValue()}, not set {p.Sentinel ?? "null"}")
            .Should().BeEmpty("saving the \"not set\" value would store the default instead: add HasSentinel(the default)");
    }

    private static bool IsEnumOrBool(Type type)
    {
        Type plain = Nullable.GetUnderlyingType(type) ?? type;
        return plain.IsEnum || plain == typeof(bool);
    }

    // A default can be configured as the enum or as what is stored for it (its name or number).
    private static object? AsModelValue(IProperty property, object? value)
    {
        Type plain = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        if (value is null || value.GetType() == plain || !plain.IsEnum) return value;
        return value is string name ? Enum.Parse(plain, name) : Enum.ToObject(plain, value);
    }
}
