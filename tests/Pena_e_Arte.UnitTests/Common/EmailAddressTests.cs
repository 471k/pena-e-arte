using FluentAssertions;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.UnitTests.Common;

public class EmailAddressTests
{
    [Theory]
    [InlineData("ana@example.com", "ana@example.com")]
    [InlineData("Ana@Example.com", "ana@example.COM")]
    [InlineData("jörg@exämple.com", "JÖRG@EXÄMPLE.COM")]
    public void TheSameLetters_AreOneAddress_WhateverTheirCase(string first, string second) =>
        EmailAddress.Same(first, second).Should().BeTrue();

    [Theory]
    [InlineData("ana@example.com", "ana@exàmple.com")]
    [InlineData("ana@example.com", "ána@example.com")]
    [InlineData("ana@example.com", "ana@example.com ")]
    [InlineData("ana@example.com", "ana@exam\u200Bple.com")] // a letter that isn't shown
    [InlineData("nis@example.com", "n\u0131s@example.com")]  // the i without a dot
    [InlineData("nis@example.com", "ni\u017F@example.com")]  // the long s
    [InlineData("kim@example.com", "\u212Aim@example.com")]  // the Kelvin sign
    [InlineData("ana@example.com", null)]
    [InlineData(null, "ana@example.com")]
    [InlineData(null, null)]
    public void AnythingElse_IsNot(string? first, string? second) =>
        EmailAddress.Same(first, second).Should().BeFalse();
}
