using Reacao.App.Localization;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Nome de classe na tela (como o "ShedOp" do cartão do assistente): cada operação de ligação precisa do nome na lista
/// de operações, nas duas línguas. Antes, perfil e plano de referência apareciam como "[connections.opname.ProfileOperation]1".
/// </summary>
public class InternalNamesTests
{
    [Fact]
    public void Toda_operacao_de_ligacao_tem_nome_nas_duas_linguas()
    {
        var types = typeof(ConnectionOperation).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(ConnectionOperation).IsAssignableFrom(t)).Select(t => t.Name).ToList();
        Assert.NotEmpty(types);
        foreach (var language in Localizer.Languages)
        {
            var l = new Localizer(language);
            Assert.DoesNotContain(types, t => l["connections.opname." + t].StartsWith('['));
        }
    }
}
