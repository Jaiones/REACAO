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

    [Theory]
    [InlineData("P1 1º pavimento = P3 1º pavimento", "P1 1º pavimento", "P3 1º pavimento")]
    [InlineData("P2 e P15 (5º e 6º pavimento)", "P2 5º pavimento", "P2 6º pavimento", "P15 5º pavimento", "P15 6º pavimento")]
    [InlineData("P1 (5º a 7º pavimento) = P3 (4º pavimento e Cobertura)", "P1 5º pavimento", "P1 6º pavimento", "P1 7º pavimento", "P3 4º pavimento", "P3 Cobertura")]
    [InlineData("P1, P3 e P14 (4º, 6º e 7º pavimento)", "P1 4º pavimento", "P1 6º pavimento", "P1 7º pavimento", "P3 4º pavimento", "P3 6º pavimento", "P3 7º pavimento",
        "P14 4º pavimento", "P14 6º pavimento", "P14 7º pavimento")]
    [InlineData("V103, V203, …, V503 = V106, V206, …, V506", "V103", "V106", "V203", "V206", "V303", "V306", "V403", "V406", "V503", "V506")]
    [InlineData("V103, V303 = V106, V206, V406, V506 = V107, V207, …, V407", "V103", "V106", "V107", "V206", "V207", "V303", "V307", "V406", "V407", "V506")]
    public void Title_of_equal_pieces_fits_in_one_line(string expected, params string[] names) => Assert.Equal(expected, RevitSheetNames.Title(names));
}
