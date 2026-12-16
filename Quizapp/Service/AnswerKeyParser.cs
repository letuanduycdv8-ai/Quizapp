// File: QuizApp/Services/AnswerKeyParser.cs

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using QuizApp.Models;

namespace QuizApp.Services;

public sealed class AnswerKeyParser : IAnswerKeyParser
{
    private static readonly char[] AnswerSeparators = { ',', ';', ' ', '\t' };

    // Dòng có dạng mục: [từ khoá] [№] số + (. ) :) + phần còn lại.
    // - (?!\d): loại "3.14", "12:30" khỏi bị coi là số câu.
    // - \d{1,3}: số câu tối đa 3 chữ số.
    private static readonly Regex EntryRegex = new(
        @"^\s*(?<kw>Câu\s+hỏi|Câu|Вопрос|Question)?\s*№?\s*(?<num>\d{1,3})\s*[.)\:](?!\d)\s*(?<rest>.*)$",
        RegexOptions.Compiled |
        RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant);

    private static readonly Regex ExplanationLabelRegex = new(
        @"^\s*(Giải\s+thích|Giai\s+thich|Объяснение|Explanation)\s*:\s*",
        RegexOptions.Compiled |
        RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant);

    public (IReadOnlyList<AnswerKeyEntry> Entries, IReadOnlyList<ImportIssue> Issues)
        Parse(IReadOnlyList<string> lines)
    {
        var entries = new List<AnswerKeyEntry>();
        var issues = new List<ImportIssue>();
        var seenNumbers = new HashSet<int>();

        int currentIndex = -1;

        foreach (string rawLine in lines)
        {
            string line = Clean(rawLine);

            if (line.Length == 0)
                continue;

            Match match = EntryRegex.Match(line);

            if (match.Success)
            {
                string rest = match.Groups["rest"].Value.Trim();

                SplitAnswer(rest, out string answerPart, out string? explanation);
                string[] tokens = Tokenize(answerPart);

                // Là mục mới khi có từ khoá ("Câu 5:") hoặc phần đáp án trông như đáp án.
                // Dòng như "1) Mã hoá bảo vệ..." (từ đầu dài hơn 1 ký tự) KHÔNG phải mục mới:
                // nó là dòng nối tiếp của giải thích.
                if (match.Groups["kw"].Success || LooksLikeAnswer(tokens))
                {
                    int number = int.Parse(
                        match.Groups["num"].Value,
                        CultureInfo.InvariantCulture);

                    if (!seenNumbers.Add(number))
                    {
                        issues.Add(new ImportIssue(
                            IssueSeverity.Warning,
                            number,
                            $"Số câu {number} trong file đáp án bị trùng."));
                    }

                    if (!TryReadKeys(tokens, out List<string> keys))
                    {
                        issues.Add(new ImportIssue(
                            IssueSeverity.Error,
                            number,
                            $"Không đọc được đáp án của câu {number}."));

                        currentIndex = -1;
                        continue;
                    }

                    entries.Add(new AnswerKeyEntry(number, keys, explanation));
                    currentIndex = entries.Count - 1;
                    continue;
                }
            }

            // Dòng nối tiếp: thêm vào giải thích của mục trước (xuống dòng giữa các đoạn).
            if (currentIndex < 0)
                continue;

            AnswerKeyEntry previous = entries[currentIndex];
            bool hasExplanation = !string.IsNullOrEmpty(previous.Explanation);

            // Nếu mục trước chưa có giải thích, dòng này có thể mở đầu bằng nhãn "Giải thích:".
            string text = hasExplanation
                ? line
                : ExplanationLabelRegex.Replace(line, string.Empty, 1).Trim();

            if (text.Length == 0)
                continue;

            entries[currentIndex] = previous with
            {
                Explanation = hasExplanation
                    ? previous.Explanation + "\n" + text
                    : text
            };
        }

        return (entries, issues);
    }

    // Tách tại '|' đầu tiên: trước là đáp án, sau là giải thích (bỏ nhãn nếu có).
    private static void SplitAnswer(
        string rest,
        out string answerPart,
        out string? explanation)
    {
        int separator = rest.IndexOf('|');

        if (separator < 0)
        {
            answerPart = rest;
            explanation = null;
            return;
        }

        answerPart = rest[..separator].Trim();

        string text = ExplanationLabelRegex
            .Replace(rest[(separator + 1)..].Trim(), string.Empty, 1)
            .Trim();

        explanation = text.Length == 0 ? null : text;
    }

    private static string[] Tokenize(string answerPart) =>
        answerPart
            .Split(AnswerSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.TrimEnd('.'))   // "B." => "B"
            .Where(t => t.Length > 0)
            .ToArray();

    // Trông như phần đáp án: rỗng (vd "7. | ...") hoặc từ đầu là MỘT chữ cái.
    private static bool LooksLikeAnswer(string[] tokens) =>
        tokens.Length == 0 ||
        (tokens[0].Length == 1 && char.IsLetter(tokens[0][0]));

    // Mọi token phải là một nhãn hợp lệ (A–H, gồm Cyrillic giống Latin) theo OptionKey.
    // Kết quả: không trùng, sắp xếp A→H.
    private static bool TryReadKeys(string[] tokens, out List<string> keys)
    {
        keys = new List<string>();

        if (tokens.Length == 0)
            return false;

        foreach (string token in tokens)
        {
            if (token.Length != 1 || !OptionKey.TryNormalize(token[0], out string key))
                return false;

            keys.Add(key);
        }

        keys = keys
            .Distinct()
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        return true;
    }

    private static string Clean(string? raw)
    {
        string s = raw ?? string.Empty;

        try
        {
            s = s.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // Chuỗi Unicode không hợp lệ: giữ nguyên.
        }

        return s.Replace("\u200B", string.Empty)
                .Replace("\uFEFF", string.Empty)
                .Replace('\u00A0', ' ')
                .Trim();
    }
}
