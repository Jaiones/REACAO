using Reacao.Codes.Design;
using Xunit;

namespace Reacao.Codes.Tests.Design;

// Toda pendência diz se pode ser contra a segurança e o que fazer: código novo em PendingChecks.Codes sem registro em
// PendingReasons quebra este teste (coordenador, 26/12).
public sealed class PendingReasonsTests
{
    [Fact]
    public void Every_pending_code_has_a_reason_with_an_action()
    {
        Assert.All(PendingChecks.Codes, code =>
        {
            Assert.True(PendingReasons.IsKnown(code), $"{code} sem registro em PendingReasons");
            Assert.False(string.IsNullOrWhiteSpace(PendingReasons.Of(code).Action));
        });
    }

    [Fact]
    public void Unknown_code_counts_as_unsafe()
    {
        Assert.True(PendingReasons.Of("CODIGO_QUE_NAO_EXISTE").Unsafe);
    }
}
