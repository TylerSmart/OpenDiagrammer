namespace App.Core.Boards;

public interface IBoardImageRenderer
{
    RenderedBoardImageDto RenderSvgToPng(
        string svg,
        int logicalWidth,
        int logicalHeight,
        double scale = 1.5,
        int maxDimension = 1600
    );
}
