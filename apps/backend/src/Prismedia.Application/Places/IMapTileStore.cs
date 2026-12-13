using Prismedia.Domain.Entities;

namespace Prismedia.Application.Places;

/// <summary>Holds the drawings the map is made of.</summary>
public interface IMapTileStore {
    /// <summary>Reads one tile.</summary>
    /// <param name="layer">What the tile shows.</param>
    /// <param name="zoom">Zoom level.</param>
    /// <param name="column">Column, from the 180th meridian eastwards.</param>
    /// <param name="row">Row, from the north southwards.</param>
    /// <returns>A vector tile compressed with gzip, or null when there is nothing to draw.</returns>
    ReadOnlyMemory<byte>? Read(MapLayer layer, int zoom, int column, int row);
}
