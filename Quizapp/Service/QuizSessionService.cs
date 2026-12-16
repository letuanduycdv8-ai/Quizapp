// File: QuizApp/Services/QuizSessionService.cs

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using QuizApp.Models;

namespace QuizApp.Services;

/// <summary>
/// Logic một phiên thi (không phụ thuộc giao diện).
/// Thời gian tính bằng TimeProvider (đồng hồ thật), KHÔNG đếm số lần tick:
/// DispatcherTimer bị trễ dần và dừng khi máy ngủ, đếm tick sẽ làm lệch giờ thi.
/// </summary>
public sealed class QuizSessionService : IDisposable
{
    // Phương án có nội dung phụ thuộc vị trí/nhãn ("Cả A và B", "Tất cả đáp án trên", "Все вышеперечисленное"...)
    // => không xáo phương án của câu đó, nếu không câu sẽ vô nghĩa.
    private static readonly Regex OrderDependentOption = new(
        @"tất\s+cả|cả\s+\p{L}+\s+(?:và|đều)|không\s+có\s+đáp\s+án|đáp\s+án\s+trên|phương\s+án\s+trên|" +
        @"вышеперечисленн|все\s+(?:ответы|варианты|перечисленн)|ни\s+один|\bоба\b|" +
        @"\bboth\b|all\s+of\s+the\s+above|none\s+of\s+the\s+above|" +
        @"\b[A-H]\s*(?:,|và|и|and|&|\+)\s*[A-H]\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private sealed record SessionQuestionState(
        QuizItem SourceItem,
        Question DisplayQuestion,
        IReadOnlyDictionary<string, string> DisplayToOriginalKey,
        IReadOnlyDictionary<string, string> OriginalToDisplayKey);

    private readonly List<SessionQuestionState> _states;
    private readonly Dictionary<int, int> _numberToIndex = new();
    private readonly Dictionary<int, IReadOnlyList<string>> _selectedDisplayKeys = new();
    private readonly IQuizTimer? _timer;
    private readonly TimeProvider _time;
    private readonly long _startTimestamp;

    private TimeSpan? _frozenElapsed;
    private QuizResult? _submittedResult;
    private bool _disposed;

    /// <summary>Câu hỏi theo thứ tự hiển thị. Question.Number là số GỐC; khi xáo câu, hãy hiển thị theo vị trí (1..N).</summary>
    public IReadOnlyList<Question> Questions { get; }
    public QuizMode Mode { get; }
    public TimeSpan? Limit { get; }
    public bool IsSubmitted => _submittedResult is not null;

    /// <summary>Thời gian đã làm bài; đóng băng tại lúc nộp.</summary>
    public TimeSpan ElapsedTime => _frozenElapsed ?? _time.GetElapsedTime(_startTimestamp);

    /// <summary>Thời gian còn lại (null nếu không giới hạn giờ).</summary>
    public TimeSpan? RemainingTime
    {
        get
        {
            if (Limit is not { } limit)
                return null;

            TimeSpan remaining = limit - ElapsedTime;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    /// <summary>Mỗi nhịp: tham số là thời gian còn lại (có giờ) hoặc thời gian đã làm (không giờ).</summary>
    public event EventHandler<TimeSpan>? Tick;

    /// <summary>Phát sau khi hết giờ và đã tự nộp bài.</summary>
    public event EventHandler<QuizResult>? TimeExpired;

    public QuizSessionService(
        IReadOnlyList<QuizItem> items,
        QuizMode mode,
        TimeSpan? limit,
        bool shuffleQuestions,
        bool shuffleOptions,
        Random? rng = null,
        IQuizTimer? timer = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (mode == QuizMode.Timed)
        {
            if (limit is null || limit <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(limit), "Chế độ có giờ cần thời gian giới hạn lớn hơn 0.");

            ArgumentNullException.ThrowIfNull(timer);
        }

        Mode = mode;
        Limit = mode == QuizMode.Timed ? limit : null;
        _timer = timer;
        _time = timeProvider ?? TimeProvider.System;

        Random random = rng ?? Random.Shared;
        List<QuizItem> ordered = items.ToList();

        if (shuffleQuestions && ordered.Count > 1)
            Shuffle(ordered, random);

        _states = new List<SessionQuestionState>(ordered.Count);
        var displayQuestions = new List<Question>(ordered.Count);

        for (int i = 0; i < ordered.Count; i++)
        {
            SessionQuestionState state = BuildQuestionState(ordered[i], shuffleOptions, random);

            if (!_numberToIndex.TryAdd(state.DisplayQuestion.Number, i))
            {
                throw new ArgumentException(
                    $"Số câu {state.DisplayQuestion.Number} bị trùng trong danh sách câu hỏi.", nameof(items));
            }

            _states.Add(state);
            displayQuestions.Add(state.DisplayQuestion);
        }

        Questions = displayQuestions.AsReadOnly();

        _startTimestamp = _time.GetTimestamp();

        if (_timer is not null)
        {
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += OnTimerTick;
            _timer.Start();
        }
    }

    public void SelectAnswer(int questionNumber, IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);

        if (IsSubmitted || !_numberToIndex.TryGetValue(questionNumber, out int index))
            return;

        SessionQuestionState state = _states[index];

        string[] validKeys = keys
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(NormalizeKey)
            .Where(k => state.DisplayToOriginalKey.ContainsKey(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => GetDisplayOrderIndex(state.DisplayQuestion.Options, k))
            .ToArray();

        if (validKeys.Length == 0)
            _selectedDisplayKeys.Remove(questionNumber);
        else
            _selectedDisplayKeys[questionNumber] = validKeys;
    }

    /// <summary>
    /// True nếu câu có nhiều hơn một đáp án đúng, để giao diện dùng ô chọn nhiều (CheckBox)
    /// thay vì nút chọn một (RadioButton). Chỉ lộ SỐ LƯỢNG đáp án đúng, không lộ đáp án.
    /// </summary>
    public bool IsMultipleAnswer(int questionNumber) =>
        _numberToIndex.TryGetValue(questionNumber, out int index) &&
        _states[index].SourceItem.Answer.CorrectKeys.Count > 1;

    public QuizResult Submit()
    {
        if (_submittedResult is not null)
            return _submittedResult;

        _frozenElapsed = _time.GetElapsedTime(_startTimestamp);
        StopTimer();

        int correctCount = 0;
        int wrongCount = 0;
        int blankCount = 0;
        var reviewItems = new List<ReviewItem>(_states.Count);

        foreach (SessionQuestionState state in _states)
        {
            Question question = state.DisplayQuestion;
            AnswerKeyEntry answer = state.SourceItem.Answer;

            IReadOnlyList<string> userDisplayKeys =
                _selectedDisplayKeys.TryGetValue(question.Number, out IReadOnlyList<string>? selected)
                    ? selected
                    : Array.Empty<string>();

            HashSet<string> correctOriginalKeys = answer.CorrectKeys
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Select(NormalizeKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            string[] correctDisplayKeys = correctOriginalKeys
                .Where(orig => state.OriginalToDisplayKey.ContainsKey(orig))
                .Select(orig => state.OriginalToDisplayKey[orig])
                .OrderBy(k => GetDisplayOrderIndex(question.Options, k))
                .ToArray();

            bool isCorrect = false;

            if (userDisplayKeys.Count == 0)
            {
                blankCount++;
            }
            else
            {
                HashSet<string> userOriginalKeys = userDisplayKeys
                    .Select(dk => state.DisplayToOriginalKey[dk])
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                // Đúng khi chọn khớp CHÍNH XÁC tập đáp án đúng (câu nhiều đáp án: chọn thiếu hoặc thừa đều sai).
                isCorrect = correctOriginalKeys.Count > 0 && userOriginalKeys.SetEquals(correctOriginalKeys);

                if (isCorrect)
                    correctCount++;
                else
                    wrongCount++;
            }

            reviewItems.Add(new ReviewItem(
                QuestionText: question.Text,
                Options: question.Options,
                UserKeys: userDisplayKeys,
                CorrectKeys: correctDisplayKeys,
                IsCorrect: isCorrect,
                Explanation: answer.Explanation));
        }

        double score = _states.Count == 0
            ? 0.0
            : Math.Round(10.0 * correctCount / _states.Count, 2, MidpointRounding.AwayFromZero);

        _submittedResult = new QuizResult(
            CorrectCount: correctCount,
            WrongCount: wrongCount,
            BlankCount: blankCount,
            Score: score,
            ReviewItems: reviewItems.AsReadOnly());

        return _submittedResult;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        StopTimer();
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (IsSubmitted)
            return;

        if (Mode == QuizMode.Timed)
        {
            TimeSpan remaining = RemainingTime ?? TimeSpan.Zero;
            Tick?.Invoke(this, remaining);

            // Người dùng có thể đã nộp bài trong handler của Tick.
            if (remaining <= TimeSpan.Zero && !IsSubmitted)
            {
                QuizResult result = Submit();
                TimeExpired?.Invoke(this, result);
            }
        }
        else
        {
            Tick?.Invoke(this, ElapsedTime);
        }
    }

    private void StopTimer()
    {
        if (_timer is null)
            return;

        _timer.Tick -= OnTimerTick;
        _timer.Stop();
    }

    private static SessionQuestionState BuildQuestionState(QuizItem item, bool shuffleOptions, Random random)
    {
        Question source = item.Question;
        List<Option> working = source.Options.ToList();

        bool shuffle = shuffleOptions &&
                       working.Count > 1 &&
                       !working.Any(o => OrderDependentOption.IsMatch(o.Text));

        if (shuffle)
            Shuffle(working, random);

        var displayOptions = new List<Option>(working.Count);
        var displayToOriginal = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var originalToDisplay = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < working.Count; i++)
        {
            string origKey = NormalizeKey(working[i].Key);
            string displayKey = shuffle ? IndexToKey(i) : origKey;

            displayOptions.Add(new Option(displayKey, working[i].Text));
            displayToOriginal[displayKey] = origKey;
            originalToDisplay[origKey] = displayKey;
        }

        var displayQuestion = new Question(source.Number, source.Text, displayOptions.AsReadOnly());

        return new SessionQuestionState(item, displayQuestion, displayToOriginal, originalToDisplay);
    }

    private static void Shuffle<T>(IList<T> list, Random random)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private static string IndexToKey(int index)
    {
        string result = string.Empty;
        int n = index;

        do
        {
            result = (char)('A' + (n % 26)) + result;
            n = (n / 26) - 1;
        }
        while (n >= 0);

        return result;
    }

    private static string NormalizeKey(string key) => key.Trim().ToUpperInvariant();

    private static int GetDisplayOrderIndex(IReadOnlyList<Option> options, string displayKey)
    {
        for (int i = 0; i < options.Count; i++)
        {
            if (string.Equals(options[i].Key, displayKey, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return int.MaxValue;
    }
}
