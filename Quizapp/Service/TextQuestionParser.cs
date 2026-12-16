// File: QuizApp/Services/TextQuestionParser.cs

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using QuizApp.Models;

namespace QuizApp.Services;

public sealed class TextQuestionParser : IQuestionParser
{
    // Dòng bắt đầu câu hỏi: [từ khoá] [№] số + (. ) :) + [nội dung].
    // - (?!\d) sau dấu câu: loại "3.14", "12:30" khỏi bị coi là số câu.
    // - \d{1,3}: số câu tối đa 3 chữ số, loại năm như "2024." đầu dòng.
    // - nội dung có thể rỗng ("Câu 1." rồi nội dung ở dòng sau).
    private static readonly Regex QuestionRegex = new(
        @"^\s*(?<kw>Câu\s+hỏi|Câu|Вопрос|Question)?\s*№?\s*(?<num>\d{1,3})\s*[.)\:](?!\d)\s*(?<text>.*)$",
        RegexOptions.Compiled |
        RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant);

    // Dòng có dạng phương án: một chữ cái + (. hoặc )) + nội dung.
    // Việc chữ cái có hợp lệ (A–H, kể cả Cyrillic giống Latin) do OptionKey quyết định.
    private static readonly Regex OptionRegex = new(
        @"^\s*(?<key>\p{L})\s*[.)]\s*(?<text>.*)$",
        RegexOptions.Compiled |
        RegexOptions.CultureInvariant);

    public (IReadOnlyList<Question> Questions, IReadOnlyList<ImportIssue> Issues)
        Parse(IReadOnlyList<string> lines)
    {
        var questions = new List<Question>();
        var issues = new List<ImportIssue>();

        QuestionBuilder? current = null;
        OptionBuilder? currentOption = null;

        var seenNumbers = new HashSet<int>();
        int? previousNumber = null;

        void FinalizeQuestion()
        {
            if (current == null)
                return;

            string text = current.Text.ToString().Trim();

            if (text.Length == 0)
            {
                issues.Add(new ImportIssue(
                    IssueSeverity.Error,
                    current.Number,
                    $"Câu hỏi {current.Number} không có nội dung."));
                current.IsInvalid = true;
            }

            if (current.Options.Count < 2)
            {
                issues.Add(new ImportIssue(
                    IssueSeverity.Error,
                    current.Number,
                    $"Câu hỏi {current.Number} có ít hơn 2 phương án."));
                current.IsInvalid = true;
            }

            foreach (OptionBuilder option in current.Options)
            {
                if (option.Text.Length == 0)
                {
                    issues.Add(new ImportIssue(
                        IssueSeverity.Error,
                        current.Number,
                        $"Câu hỏi {current.Number}: phương án {option.Key} không có nội dung."));
                    current.IsInvalid = true;
                }
            }

            if (!current.IsInvalid)
            {
                questions.Add(new Question(
                    current.Number,
                    text,
                    current.Options
                        .Select(o => new Option(o.Key, o.Text.ToString().Trim()))
                        .ToList()));
            }

            current = null;
            currentOption = null;
        }

        foreach (string rawLine in lines)
        {
            string line = Clean(rawLine);

            if (line.Length == 0)
                continue;

            // 1) Dòng bắt đầu câu hỏi mới?
            Match questionMatch = QuestionRegex.Match(line);

            if (questionMatch.Success && IsNewQuestion(questionMatch, current))
            {
                FinalizeQuestion();

                int number = int.Parse(
                    questionMatch.Groups["num"].Value,
                    CultureInfo.InvariantCulture);

                if (!seenNumbers.Add(number))
                {
                    issues.Add(new ImportIssue(
                        IssueSeverity.Warning,
                        number,
                        $"Số câu hỏi {number} bị trùng."));
                }
                else if (previousNumber.HasValue &&
                         number != previousNumber.Value + 1)
                {
                    issues.Add(new ImportIssue(
                        IssueSeverity.Warning,
                        number,
                        $"Số câu hỏi bị nhảy cách: sau câu {previousNumber.Value} là câu {number}."));
                }

                previousNumber = number;

                current = new QuestionBuilder(
                    number,
                    questionMatch.Groups["text"].Value.Trim());

                currentOption = null;
                continue;
            }

            // 2) Dòng có dạng phương án?
            Match optionMatch = OptionRegex.Match(line);

            if (optionMatch.Success)
            {
                string label = optionMatch.Groups["key"].Value;

                if (OptionKey.TryNormalize(label[0], out string key))
                {
                    if (current == null)
                    {
                        issues.Add(new ImportIssue(
                            IssueSeverity.Error,
                            null,
                            $"Phương án xuất hiện trước câu hỏi: {line}"));
                        continue;
                    }

                    if (current.Options.Any(o => o.Key == key))
                    {
                        issues.Add(new ImportIssue(
                            IssueSeverity.Error,
                            current.Number,
                            $"Câu hỏi {current.Number} có nhãn phương án {key} bị trùng; phương án trùng đã bị bỏ qua."));
                        current.IsInvalid = true;
                        continue;
                    }

                    currentOption = new OptionBuilder(
                        key,
                        optionMatch.Groups["text"].Value.Trim());

                    current.Options.Add(currentOption);
                    continue;
                }

                // Giống phương án nhưng nhãn không hỗ trợ (vd "Б."): không im lặng nuốt.
                issues.Add(new ImportIssue(
                    IssueSeverity.Error,
                    current?.Number,
                    current is null
                        ? $"Phương án có nhãn '{label}' không được hỗ trợ (chỉ A–H): {Shorten(line)}."
                        : $"Câu hỏi {current.Number}: nhãn phương án '{label}' không được hỗ trợ (chỉ A–H): {Shorten(line)}."));
                if (current != null)
                    current.IsInvalid = true;
                continue;
            }

            // 3) Còn lại: dòng nối tiếp của nội dung hiện tại.
            if (current == null)
                continue;

            AppendLine(currentOption?.Text ?? current.Text, line);
        }

        FinalizeQuestion();

        return (questions, issues);
    }

    // Số có từ khoá ("Câu 3.") luôn là câu mới.
    // Số trần ("3)") chỉ là câu mới khi chưa có câu nào, hoặc câu hiện tại đã có phương án;
    // nếu không, đó là mục đánh số nằm trong đề ("1) ... 2) ...") => thuộc nội dung câu hỏi.
    private static bool IsNewQuestion(Match match, QuestionBuilder? current) =>
        match.Groups["kw"].Success ||
        current == null ||
        current.Options.Count > 0;

    private static string Clean(string? raw)
    {
        string s = raw ?? string.Empty;

        try
        {
            // Chữ Việt có thể ở dạng tổ hợp (NFD) khi copy từ một số nguồn.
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

    private static string Shorten(string line) =>
        line.Length <= 40 ? line : line[..40] + "…";

    private static void AppendLine(StringBuilder builder, string line)
    {
        if (builder.Length > 0)
            builder.Append(' ');

        builder.Append(line.Trim());
    }

    private sealed class QuestionBuilder
    {
        public int Number { get; }
        public StringBuilder Text { get; }
        public List<OptionBuilder> Options { get; } = new();
        public bool IsInvalid { get; set; }

        public QuestionBuilder(int number, string text)
        {
            Number = number;
            Text = new StringBuilder(text);
        }
    }

    private sealed class OptionBuilder
    {
        public string Key { get; }
        public StringBuilder Text { get; }

        public OptionBuilder(string key, string text)
        {
            Key = key;
            Text = new StringBuilder(text);
        }
    }
}
