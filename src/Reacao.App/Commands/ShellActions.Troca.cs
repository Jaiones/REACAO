namespace Reacao.App.Commands;

// Importar e exportar o modelo (IFC, DXF, CSV), em arquivo próprio para não esbarrar no fim do BuiltInCommands.cs.
public partial interface IShellActions
{
    /// <summary>Abre um IFC, DXF ou CSV como projeto novo, não salvo (extensão sem ponto: ifc, dxf, csv).</summary>
    void ImportModel(string extension) { }

    /// <summary>Grava o modelo aberto em IFC, DXF ou CSV.</summary>
    void ExportModel(string extension) { }

    /// <summary>Grava as plantas dos níveis em PDF, em escala.</summary>
    void ExportPlans() { }

    /// <summary>Atualiza o modelo aberto pelo pacote do Revit, sem perder cargas e critérios (ADR 0180).</summary>
    void UpdateFromRevit() { }
}
