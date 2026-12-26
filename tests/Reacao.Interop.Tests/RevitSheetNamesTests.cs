using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Interop.Tests;

public class RevitSheetNamesTests
{
    [Theory]
    [InlineData("P1 a P4", "P1", "P2", "P4", "P3")]
    [InlineData("P1, P6", "P1", "P6")]
    [InlineData("S1, B2, S3", "S1", "B2", "S3")]
    [InlineData("V1, V3 e mais 2", "V1", "V3", "V5", "V9")]
    [InlineData("Viga A, V2, V3", "Viga A", "V2", "V3")]
    public void Names_of_a_sheet_fit_in_one_line(string expected, params string[] names) => Assert.Equal(expected, RevitSheetNames.Of(names));
}
