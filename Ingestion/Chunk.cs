namespace LocalRagAgent.Ingestion;

/// <summary>
/// Фрагмент текста документа с метаданными для последующего поиска.
/// </summary>
public sealed class Chunk
{
    public Chunk(string text, string source, int page, int index)
    {
        Text = text;
        Source = source;
        Page = page;
        Index = index;
    }

    /// <summary>
    /// Текст фрагмента.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Путь или иной идентификатор исходного документа.
    /// </summary>
    public string Source { get; }

    /// <summary>
    /// Номер страницы, начиная с 1. Для .txt и .md равен 1.
    /// </summary>
    public int Page { get; }

    /// <summary>
    /// Порядковый номер фрагмента в документе, начиная с 0.
    /// </summary>
    public int Index { get; }
}
