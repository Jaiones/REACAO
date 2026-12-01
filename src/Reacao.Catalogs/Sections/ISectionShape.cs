namespace Reacao.Catalogs.Sections;

/// <summary>Seção transversal com nome e propriedades geométricas.</summary>
public interface ISectionShape
{
    /// <summary>Nome de exibição, por exemplo "W 310 x 38,7" ou "Retângulo 0,2 x 0,5".</summary>
    string Name { get; }

    /// <summary>Propriedades geométricas nos eixos centroidais da seção.</summary>
    SectionProperties Properties { get; }
}
