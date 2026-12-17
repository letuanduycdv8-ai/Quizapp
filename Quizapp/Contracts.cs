// File: QuizApp/Contracts.cs
//
// Các kiểu dữ liệu và interface DÙNG CHUNG giữa các phần của chương trình.
// Mọi file khác (parser, reader, service, ViewModel) đều dựa vào chữ ký ở đây.
// Không đổi tên/chữ ký khi chưa báo: đổi ở đây là phải sửa mọi nơi khác.

using System.Collections.Generic;

namespace QuizApp.Models
{
    /// <summary>Một phương án trả lời. Key là nhãn chuẩn hoá "A".."H".</summary>
    public record Option(string Key, string Text);

    public record Question(int Number, string Text, IReadOnlyList<Option> Options);

    /// <summary>Một dòng của file đáp án. CorrectKeys: không trùng, sắp xếp A→H. Explanation có thể null.</summary>
    public record AnswerKeyEntry(int Number, IReadOnlyList<string> CorrectKeys, string? Explanation);

    /// <summary>Một câu đã ghép với đáp án, sẵn sàng đưa vào bài thi.</summary>
    public record QuizItem(Question Question, AnswerKeyEntry Answer);

    public enum IssueSeverity { Warning, Error }

    /// <summary>Một vấn đề phát hiện khi nhập file. QuestionNumber = null nếu vấn đề không gắn với câu cụ thể.</summary>
    public record ImportIssue(IssueSeverity Severity, int? QuestionNumber, string Message);

    /// <summary>Kết quả nhập file: Items chỉ gồm câu dùng được; có Error trong Issues nghĩa là file cần sửa.</summary>
    public record ImportResult(IReadOnlyList<QuizItem> Items, IReadOnlyList<ImportIssue> Issues);

    /// <summary>Kết quả một câu sau khi nộp bài, dùng cho màn hình xem lại.</summary>
    public record ReviewItem(
        string QuestionText,
        IReadOnlyList<Option> Options,
        IReadOnlyList<string> UserKeys,
        IReadOnlyList<string> CorrectKeys,
        bool IsCorrect,
        string? Explanation);

    /// <summary>Kết quả tổng hợp của một phiên thi.</summary>
    public record QuizResult(
        int CorrectCount,
        int WrongCount,
        int BlankCount,
        double Score,
        IReadOnlyList<ReviewItem> ReviewItems)
    {
        public int TotalQuestions => ReviewItems.Count;
    }

    public enum QuizMode { Untimed, Timed }
}

namespace QuizApp.Services
{
    using QuizApp.Models;

    /// <summary>Đọc .txt hoặc .docx thành danh sách dòng.</summary>
    public interface IDocumentTextReader
    {
        IReadOnlyList<string> ReadLines(string path);
    }

    public interface IQuestionParser
    {
        (IReadOnlyList<Question> Questions, IReadOnlyList<ImportIssue> Issues)
            Parse(IReadOnlyList<string> lines);
    }

    public interface IAnswerKeyParser
    {
        (IReadOnlyList<AnswerKeyEntry> Entries, IReadOnlyList<ImportIssue> Issues)
            Parse(IReadOnlyList<string> lines);
    }

    public interface IQuizImportService
    {
        ImportResult Import(string questionsPath, string answersPath);
    }
}
