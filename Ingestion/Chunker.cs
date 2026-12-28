namespace LocalRagAgent.Ingestion;

/// <summary>
/// Разбивает текст на перекрывающиеся фрагменты по границам слов, предложений и заголовков.
/// </summary>
public sealed class Chunker
{
    public const int DefaultChunkSize = 800;
    public const int DefaultOverlap = 100;

    private const int MaxHeadingLength = 100;

    private readonly int _chunkSize;
    private readonly int _overlap;

    /// <summary>
    /// Максимальный размер фрагмента в символах.
    /// </summary>
    public int ChunkSize => _chunkSize;

    /// <summary>
    /// Количество символов, на которое соседние фрагменты должны перекрываться.
    /// Фактическое перекрытие выравнивается по границе слова.
    /// </summary>
    public int Overlap => _overlap;

    /// <summary>
    /// Создаёт разбивщик текста на фрагменты.
    /// </summary>
    /// <param name="chunkSize">Максимальный размер фрагмента в символах.</param>
    /// <param name="overlap">Количество символов, общих для соседних фрагментов.</param>
    public Chunker(int chunkSize = DefaultChunkSize, int overlap = DefaultOverlap)
    {
        if (chunkSize <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(chunkSize),
                chunkSize,
                "Размер фрагмента должен быть больше нуля.");
        }

        if (overlap < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(overlap),
                overlap,
                "Перекрытие не может быть отрицательным.");
        }

        if (overlap >= chunkSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(overlap),
                overlap,
                "Перекрытие должно быть меньше размера фрагмента.");
        }

        _chunkSize = chunkSize;
        _overlap = overlap;
    }

    /// <summary>
    /// Разбивает текст на фрагменты. При достижении лимита конец фрагмента
    /// сдвигается назад к последнему пробелу или знаку конца предложения.
    /// Начало следующего фрагмента выравнивается по границе слова, а перекрытие
    /// составляет не менее <see cref="Overlap"/> символов, если рядом есть такая граница.
    /// Короткая строка без точки в конце, отделённая пустыми строками, считается
    /// заголовком и начинает новый фрагмент.
    /// Слово длиннее лимита разрезается принудительно.
    /// </summary>
    /// <param name="text">Исходный текст.</param>
    /// <param name="source">Путь или иной идентификатор исходного документа.</param>
    /// <param name="page">Номер страницы, начиная с 1.</param>
    /// <returns>Фрагменты с индексами от 0 до количества фрагментов минус 1.</returns>
    public IReadOnlyList<Chunk> Chunk(string text, string source, int page = 1)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);

        if (text.Length == 0)
        {
            return Array.Empty<Chunk>();
        }

        var chunks = new List<Chunk>();
        var index = 0;
        var headingStarts = FindHeadingStarts(text);

        if (headingStarts.Count == 0)
        {
            ChunkSegment(text, source, page, chunks, ref index);
            return chunks;
        }

        var segmentStart = 0;
        foreach (var headingStart in headingStarts)
        {
            if (headingStart > segmentStart)
            {
                var segment = text.Substring(segmentStart, headingStart - segmentStart);
                if (!string.IsNullOrWhiteSpace(segment))
                {
                    ChunkSegment(segment, source, page, chunks, ref index);
                }
            }

            segmentStart = headingStart;
        }

        var lastSegment = text.Substring(segmentStart);
        if (!string.IsNullOrWhiteSpace(lastSegment))
        {
            ChunkSegment(lastSegment, source, page, chunks, ref index);
        }

        return chunks;
    }

    private void ChunkSegment(
        string text,
        string source,
        int page,
        List<Chunk> chunks,
        ref int index)
    {
        var start = 0;

        while (start < text.Length)
        {
            var hardEnd = Math.Min(text.Length, start + _chunkSize);
            var reachedEnd = hardEnd == text.Length;
            var end = reachedEnd ? hardEnd : FindEndBoundary(text, start, hardEnd);

            chunks.Add(new Chunk(text.Substring(start, end - start), source, page, index));
            index++;

            if (reachedEnd)
            {
                break;
            }

            start = FindNextStart(text, start, end);
        }
    }

    private static List<int> FindHeadingStarts(string text)
    {
        var lines = new List<(int Start, int Length)>();
        var position = 0;

        while (position < text.Length)
        {
            var lineStart = position;
            while (position < text.Length && text[position] is not ('\r' or '\n'))
            {
                position++;
            }

            lines.Add((lineStart, position - lineStart));

            if (position < text.Length)
            {
                if (text[position] == '\r' && position + 1 < text.Length && text[position + 1] == '\n')
                {
                    position += 2;
                }
                else
                {
                    position++;
                }
            }
        }

        var headingStarts = new List<int>();

        for (var i = 0; i < lines.Count; i++)
        {
            if (!IsHeadingLine(text, lines[i].Start, lines[i].Length))
            {
                continue;
            }

            var separatedBefore = i == 0 || IsBlankLine(text, lines[i - 1].Start, lines[i - 1].Length);
            var separatedAfter = i == lines.Count - 1 || IsBlankLine(text, lines[i + 1].Start, lines[i + 1].Length);

            if (separatedBefore && separatedAfter)
            {
                headingStarts.Add(lines[i].Start);
            }
        }

        return headingStarts;
    }

    private static bool IsHeadingLine(string text, int start, int length)
    {
        var content = text.AsSpan(start, length).Trim();
        if (content.Length == 0 || content.Length > MaxHeadingLength || content[^1] == '.')
        {
            return false;
        }

        foreach (var character in content)
        {
            if (char.IsLetterOrDigit(character))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBlankLine(string text, int start, int length)
    {
        return text.AsSpan(start, length).Trim().Length == 0;
    }

    private int FindEndBoundary(string text, int start, int hardEnd)
    {
        for (var end = hardEnd; end > start; end--)
        {
            if (IsSafeCut(text, end))
            {
                return end;
            }
        }

        return hardEnd;
    }

    private int FindNextStart(string text, int currentStart, int end)
    {
        if (_overlap == 0)
        {
            return SkipWhitespace(text, end);
        }

        var target = Math.Max(currentStart + 1, end - _overlap);

        // Предпочитаем начало слова на позиции не правее целевой:
        // тогда перекрытие будет не меньше заданного.
        for (var position = Math.Min(target, end - 1); position > currentStart; position--)
        {
            if (IsWordStart(text, position) && CanAdvance(text, position, end))
            {
                return position;
            }
        }

        // Если слово на границе перекрытия длиннее заданного перекрытия,
        // берём ближайшее начало слова правее целевой позиции.
        for (var position = Math.Max(target + 1, currentStart + 1); position < end; position++)
        {
            if (IsWordStart(text, position) && CanAdvance(text, position, end))
            {
                return position;
            }
        }

        // Внутри фрагмента нет границы слова (например, одно очень длинное слово).
        // Начинаем следующий фрагмент после пробельных символов без перекрытия.
        return SkipWhitespace(text, end);
    }

    private bool CanAdvance(string text, int position, int previousEnd)
    {
        var hardEnd = Math.Min(text.Length, position + _chunkSize);
        if (hardEnd <= previousEnd)
        {
            return false;
        }

        if (hardEnd == text.Length)
        {
            return true;
        }

        var candidateEnd = FindEndBoundary(text, position, hardEnd);
        return candidateEnd > previousEnd && IsSafeCut(text, candidateEnd);
    }

    private static int SkipWhitespace(string text, int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position]))
        {
            position++;
        }

        return position;
    }

    private static bool IsSafeCut(string text, int position)
    {
        if (position >= text.Length)
        {
            return true;
        }

        if (char.IsWhiteSpace(text[position - 1]) || char.IsWhiteSpace(text[position]))
        {
            return true;
        }

        return EndsSentence(text, position);
    }

    private static bool IsWordStart(string text, int position)
    {
        if (position <= 0 || position >= text.Length || char.IsWhiteSpace(text[position]))
        {
            return false;
        }

        return char.IsWhiteSpace(text[position - 1]) || EndsSentence(text, position);
    }

    private static bool EndsSentence(string text, int position)
    {
        if (position <= 0 || !IsSentenceTerminator(text[position - 1]))
        {
            return false;
        }

        var next = position;
        while (next < text.Length && IsClosingPunctuation(text[next]))
        {
            next++;
        }

        return next == text.Length || char.IsWhiteSpace(text[next]);
    }

    private static bool IsSentenceTerminator(char value)
    {
        return value is '.' or '!' or '?' or '…';
    }

    private static bool IsClosingPunctuation(char value)
    {
        return value is '"' or '\'' or '»' or '”' or '’' or ')' or ']' or '}';
    }
}
