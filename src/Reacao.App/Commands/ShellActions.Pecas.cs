namespace Reacao.App.Commands;

// Peças definidas à mão (formato 29, ADR 00197), em arquivo próprio.
public partial interface IShellActions
{
    /// <summary>Une as barras selecionadas (alinhadas, em cadeia) numa peça.</summary>
    void JoinPiece() { }

    /// <summary>Separa as peças das barras selecionadas.</summary>
    void SplitPiece() { }

    bool HasPieceSelection => false;

    /// <summary>Numera pilares, vigas e lajes de concreto por pavimento (P1, V101, L101).</summary>
    void NumberPieces() { }
}
