using LocalRagAgent.Ingestion;

namespace LocalRagAgent.Retrieval;

/// <summary>
/// Результат векторного поиска: чанк и его оценка релевантности в Qdrant.
/// </summary>
public sealed class SearchHit
{
    public SearchHit(Chunk chunk, float score)
    {
        ArgumentNullException.ThrowIfNull(chunk);

        if (!float.IsFinite(score))
        {
            throw new ArgumentOutOfRangeException(
                nameof(score),
                score,
                "Оценка релевантности должна быть конечным числом.");
        }

        Chunk = chunk;
        Score = score;
    }

    /// <summary>
    /// Найденный чанк.
    /// </summary>
    public Chunk Chunk { get; }

    /// <summary>
    /// Оценка релевантности, возвращённая Qdrant.
    /// </summary>
    public float Score { get; }

    public string Text => Chunk.Text;

    public string Source => Chunk.Source;

    public int Page => Chunk.Page;

    public int Index => Chunk.Index;
}
