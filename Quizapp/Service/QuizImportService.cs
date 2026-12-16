// File: QuizApp/Services/QuizImportService.cs

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using QuizApp.Models;

namespace QuizApp.Services;

public sealed class QuizImportService : IQuizImportService
{
    private readonly IDocumentTextReader _documentTextReader;
    private readonly IQuestionParser _questionParser;
    private readonly IAnswerKeyParser _answerKeyParser;

    public QuizImportService(
        IDocumentTextReader documentTextReader,
        IQuestionParser questionParser,
        IAnswerKeyParser answerKeyParser)
    {
        _documentTextReader = documentTextReader
            ?? throw new ArgumentNullException(nameof(documentTextReader));

        _questionParser = questionParser
            ?? throw new ArgumentNullException(nameof(questionParser));

        _answerKeyParser = answerKeyParser
            ?? throw new ArgumentNullException(nameof(answerKeyParser));
    }

    /// <summary>
    /// Không ném exception cho lỗi dữ liệu hoặc lỗi đọc file: mọi vấn đề được trả về trong Issues.
    /// Items chỉ chứa câu dùng được (có đủ đáp án hợp lệ). Có Error nghĩa là file cần được sửa.
    /// </summary>
    public ImportResult Import(string questionsPath, string answersPath)
    {
        var issues = new List<ImportIssue>();

        // 1) Đọc cả hai file (báo lỗi của cả hai nếu cùng hỏng).
        bool questionsRead = TryRead(questionsPath, "câu hỏi", issues, out IReadOnlyList<string> questionLines);
        bool answersRead = TryRead(answersPath, "đáp án", issues, out IReadOnlyList<string> answerLines);

        if (!questionsRead || !answersRead)
            return new ImportResult(Array.Empty<QuizItem>(), issues);

        // 2) Phân tích, gom mọi vấn đề của hai parser (câu hỏi trước, đáp án sau).
        var (questions, questionIssues) = _questionParser.Parse(questionLines);
        var (answers, answerIssues) = _answerKeyParser.Parse(answerLines);

        issues.AddRange(questionIssues);
        issues.AddRange(answerIssues);

        if (questions.Count == 0)
        {
            issues.Add(Error(null,
                "Không đọc được câu hỏi nào từ file câu hỏi. " +
                "Hãy kiểm tra định dạng: dòng \"Câu 1. ...\" và các dòng phương án \"A. ...\"."));

            return new ImportResult(Array.Empty<QuizItem>(), issues);
        }

        if (answers.Count == 0)
        {
            // Một thông báo gọn thay vì một lỗi "thiếu đáp án" cho từng câu.
            issues.Add(Error(null,
                "Không đọc được đáp án nào từ file đáp án. " +
                "Hãy kiểm tra định dạng: dòng \"1. B | Giải thích: ...\"."));

            return new ImportResult(Array.Empty<QuizItem>(), issues);
        }

        // 3) Chỉ mục đáp án theo số câu. Số câu trùng: lấy mục đầu (parser đáp án đã cảnh báo).
        var answersByNumber = new Dictionary<int, AnswerKeyEntry>();

        foreach (AnswerKeyEntry answer in answers)
            answersByNumber.TryAdd(answer.Number, answer);

        // 4) Ghép câu hỏi với đáp án.
        var items = new List<QuizItem>();
        var seenQuestionNumbers = new HashSet<int>();

        foreach (Question question in questions)
        {
            // Hai câu cùng số sẽ cùng nhận một đáp án => dễ chấm sai. Giữ câu đầu, bỏ các câu sau.
            if (!seenQuestionNumbers.Add(question.Number))
            {
                issues.Add(Error(question.Number,
                    $"Số câu {question.Number} bị trùng trong file câu hỏi; " +
                    "đã giữ câu đầu tiên và bỏ qua câu này. Hãy đánh lại số cho đúng."));
                continue;
            }

            if (!answersByNumber.TryGetValue(question.Number, out AnswerKeyEntry? answer))
            {
                issues.Add(Error(question.Number,
                    $"Câu {question.Number} không có đáp án trong file đáp án."));
                continue;
            }

            // Đáp án đúng phải nằm trong các phương án của câu.
            var optionKeys = new HashSet<string>(
                question.Options.Select(o => o.Key),
                StringComparer.Ordinal);

            List<string> invalidKeys = answer.CorrectKeys
                .Where(key => !optionKeys.Contains(key))
                .ToList();

            if (invalidKeys.Count > 0)
            {
                issues.Add(Error(question.Number,
                    $"Câu {question.Number}: đáp án {string.Join(", ", invalidKeys)} " +
                    $"không có trong các phương án ({string.Join(", ", optionKeys.OrderBy(k => k, StringComparer.Ordinal))})."));
                continue;
            }

            items.Add(new QuizItem(question, answer));
        }

        // 5) Đáp án thừa (mỗi số câu cảnh báo một lần).
        var questionNumbers = new HashSet<int>(questions.Select(q => q.Number));

        foreach (int number in answersByNumber.Keys
                     .Where(n => !questionNumbers.Contains(n))
                     .OrderBy(n => n))
        {
            issues.Add(new ImportIssue(
                IssueSeverity.Warning,
                number,
                $"File đáp án có câu {number} nhưng file câu hỏi không có câu này."));
        }

        // 6) Sắp xếp theo số câu.
        List<QuizItem> sortedItems = items
            .OrderBy(item => item.Question.Number)
            .ToList();

        return new ImportResult(sortedItems, issues);
    }

    private bool TryRead(
        string path,
        string role,
        List<ImportIssue> issues,
        out IReadOnlyList<string> lines)
    {
        try
        {
            lines = _documentTextReader.ReadLines(path);
            return true;
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or NotSupportedException
               or ArgumentException or InvalidDataException)
        {
            issues.Add(Error(null, $"File {role}: {ex.Message}"));
            lines = Array.Empty<string>();
            return false;
        }
    }

    private static ImportIssue Error(int? questionNumber, string message) =>
        new(IssueSeverity.Error, questionNumber, message);
}
