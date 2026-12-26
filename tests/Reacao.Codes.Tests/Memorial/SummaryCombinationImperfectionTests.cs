using Reacao.Codes.Memorial;

namespace Reacao.Codes.Tests.Memorial;

// Resumido do galpão IBLab (26/12): os casos de imperfeição de cada caso de origem enchiam 5 de 22 páginas da tabela de
// combinações. Viram um termo por direção; o técnico mantém a expressão inteira.
public class SummaryCombinationImperfectionTests
{
    [Fact]
    public void Imperfection_terms_of_one_direction_become_one()
    {
        Assert.Equal("1,25·PP + 1,5·SC1 + 0,84·V0 + Imperfeição X (de cada caso, com o γ dele)",
            ApostilaDocument.JoinImperfections("1,25·PP + 1,5·SC1 + 0,84·V0 + 1,25·Imperfeição X (PP) + 1,5·Imperfeição X (SC1)"));
        Assert.Equal("1,25·PP − Imperfeição Y (de cada caso, com o γ dele)",
            ApostilaDocument.JoinImperfections("1,25·PP − 1,25·Imperfeição Y (PP) − 1,5·Imperfeição Y (SC1)"));
        // Um termo só, ou sem imperfeição: fica como está.
        Assert.Equal("1,25·PP + 1,25·Imperfeição X (PP)", ApostilaDocument.JoinImperfections("1,25·PP + 1,25·Imperfeição X (PP)"));
        Assert.Equal("1,25·PP + 1,5·SC1", ApostilaDocument.JoinImperfections("1,25·PP + 1,5·SC1"));
    }
}
