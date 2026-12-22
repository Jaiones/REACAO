using Reacao.Codes.Nbr;
using Reacao.Connections.Model;
using Xunit;

namespace Reacao.Connections.Tests;

// Os nomes antigos dos parafusos de alta resistência (ASTM A325 e A490, hoje ASTM F3125) ainda estão nos arquivos.
public class BoltNameTests
{
    [Fact]
    public void Old_A325_and_A490_names_still_find_the_bolt()
    {
        Assert.Same(BoltMaterial.A325, ConnectionMaterials.Bolt("ASTM A325"));
        Assert.Same(BoltMaterial.A490, ConnectionMaterials.Bolt("astm a490"));
        Assert.Throws<ArgumentException>(() => ConnectionMaterials.Bolt("ASTM A999"));
    }
}
