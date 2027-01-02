// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Kimi.Mcp;
using Xunit;

namespace XunitTest;

// The values that a failed comparison had, as Kimigayo writes them (SPEC 2.8, 22.10.2): each could stand in a test.
public sealed class ComparedValueTest
{
    [Theory]
    [InlineData(1, 1, "0", "false")]
    [InlineData(1, 1, "1", "true")]
    [InlineData(2, 8, "80", "-128")]
    [InlineData(2, 32, "c6", "198")]
    [InlineData(2, 32, "ffffffff", "-1")]
    [InlineData(2, 64, "8000000000000000", "-9223372036854775808")]
    [InlineData(2, 128, "80000000000000000000000000000000", "-170141183460469231731687303715884105728")]
    [InlineData(3, 8, "ff", "255")]
    [InlineData(3, 128, "ffffffffffffffffffffffffffffffff", "340282366920938463463374607431768211455")]
    [InlineData(5, 32, "61", "'a'")]
    [InlineData(5, 32, "20", "' '")]
    [InlineData(5, 32, "a", "'\\n'")]
    [InlineData(5, 32, "0", "'\\0'")]
    [InlineData(5, 32, "1b", "'\\e'")]
    [InlineData(5, 32, "27", "'\\''")]
    [InlineData(5, 32, "5c", "'\\\\'")]
    [InlineData(5, 32, "22", "'\"'")]
    [InlineData(5, 32, "7f", "'\\u(7f)'")]
    [InlineData(5, 32, "301", "'\\u(301)'")]
    [InlineData(5, 32, "2028", "'\\u(2028)'")]
    [InlineData(5, 32, "a0", "'\\u(a0)'")]
    [InlineData(5, 32, "200b", "'\\u(200b)'")]
    [InlineData(5, 32, "8a9e", "'語'")]
    [InlineData(5, 32, "1f600", "'😀'")]
    public void AValueIsWrittenAsALiteral(int kind, int width, string bits, string expected) => Assert.Equal(expected, ComparedValue.Of(kind, width, bits));

    // Fixed from 10^-4 to below 10^16, else with an exponent; always with a mark that it is no integer.
    [Theory]
    [InlineData(0d, "0.0")]
    [InlineData(-0d, "-0.0")]
    [InlineData(198d, "198.0")]
    [InlineData(-1.5, "-1.5")]
    [InlineData(0.1 + 0.2, "0.30000000000000004")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.00001234, "1.234e-5")]
    [InlineData(1200d, "1200.0")]
    [InlineData(1e15, "1000000000000000.0")]
    [InlineData(1234567890123456d, "1234567890123456.0")]
    [InlineData(1e16, "1e16")]
    [InlineData(1.25e300, "1.25e300")]
    [InlineData(5e-324, "5e-324")]
    [InlineData(double.MaxValue, "1.7976931348623157e308")]
    [InlineData(double.NaN, "NaN")]
    [InlineData(double.PositiveInfinity, "Infinity")]
    [InlineData(double.NegativeInfinity, "-Infinity")]
    public void AFloatingValueIsWrittenInItsShortestForm(double value, string expected)
        => Assert.Equal(expected, ComparedValue.Of(4, 64, BitConverter.DoubleToUInt64Bits(value).ToString("x", CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData(0.1f, "0.1")]
    [InlineData(16777216f, "16777216.0")]
    [InlineData(1e10f, "10000000000.0")]
    [InlineData(float.MaxValue, "3.4028235e38")]
    [InlineData(1e-45f, "1e-45")]
    public void AnF32HasTheDigitsOfItsOwnWidth(float value, string expected)
        => Assert.Equal(expected, ComparedValue.Of(4, 32, BitConverter.SingleToUInt32Bits(value).ToString("x", CultureInfo.InvariantCulture)));
}
