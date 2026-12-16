// File: QuizApp/ViewModels/TaskF_ViewModels.cs
//
// Toàn bộ ViewModel của Task F trong MỘT file (đã kiểm tra và chỉnh sửa):
//   ReviewStatus, ReviewOptionState, ReviewItemViewModel, ReviewOptionViewModel,
//   QuestionViewModel, OptionViewModel, QuizViewModel, ResultViewModel, StartViewModel, MainViewModel.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QuizApp.Models;
using QuizApp.Services;

namespace QuizApp.ViewModels;

// ============================== ReviewViewModels ==============================

public enum ReviewStatus
{
    Correct,
    Wrong,
    Blank
}

public enum ReviewOptionState
{
    /// <summary>Không phải đáp án đúng và không được chọn.</summary>
    Neutral,

    /// <summary>Đáp án đúng và người thi đã chọn.</summary>
    CorrectSelected,

    /// <summary>Đáp án đúng nhưng người thi KHÔNG chọn.</summary>
    CorrectMissed,

    /// <summary>Người thi chọn nhưng không phải đáp án đúng.</summary>
    WrongSelected
}

public partial class ReviewItemViewModel : ObservableObject
{
    internal ReviewItemViewModel(int position, ReviewItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        Position = position;
        QuestionText = item.QuestionText;

        Status = item.UserKeys.Count == 0
            ? ReviewStatus.Blank
            : item.IsCorrect
                ? ReviewStatus.Correct
                : ReviewStatus.Wrong;

        StatusText = Status switch
        {
            ReviewStatus.Correct => "Đúng",
            ReviewStatus.Wrong => "Sai",
            ReviewStatus.Blank => "Bỏ trống",
            _ => string.Empty
        };

        var correctSet = new HashSet<string>(item.CorrectKeys, StringComparer.OrdinalIgnoreCase);
        var userSet = new HashSet<string>(item.UserKeys, StringComparer.OrdinalIgnoreCase);
        var options = new List<ReviewOptionViewModel>(item.Options.Count);

        foreach (Option option in item.Options)
        {
            bool isCorrect = correctSet.Contains(option.Key);
            bool isSelected = userSet.Contains(option.Key);

            ReviewOptionState state = (isCorrect, isSelected) switch
            {
                (true, true) => ReviewOptionState.CorrectSelected,
                (true, false) => ReviewOptionState.CorrectMissed,
                (false, true) => ReviewOptionState.WrongSelected,
                (false, false) => ReviewOptionState.Neutral
            };

            options.Add(new ReviewOptionViewModel(option.Key, option.Text, state));
        }

        Options = options;
        CorrectAnswerText = "Đáp án đúng: " + string.Join(", ", item.CorrectKeys);
        Explanation = item.Explanation;
        HasExplanation = !string.IsNullOrWhiteSpace(item.Explanation);
    }

    public int Position { get; }
    public string QuestionText { get; }
    public ReviewStatus Status { get; }
    public string StatusText { get; }
    public IReadOnlyList<ReviewOptionViewModel> Options { get; }
    public string CorrectAnswerText { get; }
    public string? Explanation { get; }
    public bool HasExplanation { get; }
}

public partial class ReviewOptionViewModel : ObservableObject
{
    internal ReviewOptionViewModel(string key, string text, ReviewOptionState state)
    {
        Key = key;
        Text = text;
        State = state;
    }

    public string Key { get; }
    public string Text { get; }
    public ReviewOptionState State { get; }
}

// ============================== QuestionViewModel ==============================

public partial class QuestionViewModel : ObservableObject
{
    private bool _isAnswered;
    private bool _isUpdatingSelection;

    public QuestionViewModel(int position, Question question, bool isMultiple)
    {
        ArgumentNullException.ThrowIfNull(question);

        Position = position;
        QuestionNumber = question.Number;
        Text = question.Text;
        IsMultiple = isMultiple;
        GroupName = $"q{question.Number}";

        var options = new List<OptionViewModel>(question.Options.Count);

        foreach (Option option in question.Options)
        {
            var optionVm = new OptionViewModel(option.Key, option.Text);
            optionVm.PropertyChanged += OnOptionPropertyChanged;
            options.Add(optionVm);
        }

        Options = options;
    }

    /// <summary>Số GỐC của câu (dùng để gọi QuizSessionService.SelectAnswer), khác Position khi có xáo câu.</summary>
    internal int QuestionNumber { get; }

    public int Position { get; }
    public string Text { get; }
    public bool IsMultiple { get; }
    public string GroupName { get; }
    public IReadOnlyList<OptionViewModel> Options { get; }

    public bool IsAnswered
    {
        get => _isAnswered;
        private set => SetProperty(ref _isAnswered, value);
    }

    /// <summary>Nhãn (hiển thị) đang được chọn, theo thứ tự hiển thị.</summary>
    public IReadOnlyList<string> SelectedKeys =>
        Options.Where(o => o.IsSelected).Select(o => o.Key).ToArray();

    public event Action<QuestionViewModel>? SelectionChanged;

    private void OnOptionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OptionViewModel.IsSelected) || _isUpdatingSelection)
            return;

        if (sender is not OptionViewModel changedOption)
            return;

        _isUpdatingSelection = true;

        try
        {
            // Câu chọn một: chọn phương án mới thì bỏ chọn các phương án khác.
            if (!IsMultiple && changedOption.IsSelected)
            {
                foreach (OptionViewModel option in Options)
                {
                    if (!ReferenceEquals(option, changedOption) && option.IsSelected)
                    {
                        option.IsSelected = false;
                    }
                }
            }

            IsAnswered = Options.Any(o => o.IsSelected);
        }
        finally
        {
            _isUpdatingSelection = false;
        }

        SelectionChanged?.Invoke(this);
    }
}

public partial class OptionViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    internal OptionViewModel(string key, string text)
    {
        Key = key;
        Text = text;
    }

    public string Key { get; }
    public string Text { get; }
}

// ============================== QuizViewModel ==============================

public partial class QuizViewModel : ObservableObject, IDisposable
{
    private readonly QuizSessionService _session;
    private readonly IDialogService _dialogs;

    private string _timerText = string.Empty;
    private bool _isTimeLow;
    private int _answeredCount;
    private bool _disposed;

    public QuizViewModel(QuizSessionService session, IDialogService dialogs)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        var questions = new List<QuestionViewModel>(_session.Questions.Count);

        for (int i = 0; i < _session.Questions.Count; i++)
        {
            Question question = _session.Questions[i];
            var qvm = new QuestionViewModel(i + 1, question, _session.IsMultipleAnswer(question.Number));
            qvm.SelectionChanged += OnQuestionSelectionChanged;
            questions.Add(qvm);
        }

        Questions = questions;
        TotalCount = Questions.Count;
        IsTimed = _session.Mode == QuizMode.Timed;
        TimerCaption = IsTimed ? "Còn lại" : "Đã làm";

        TimeSpan initialTime = IsTimed
            ? (_session.RemainingTime ?? _session.Limit ?? TimeSpan.Zero)
            : _session.ElapsedTime;

        UpdateTimer(initialTime);

        _session.Tick += OnSessionTick;
        _session.TimeExpired += OnSessionTimeExpired;
    }

    public IReadOnlyList<QuestionViewModel> Questions { get; }
    public bool IsTimed { get; }
    public string TimerCaption { get; }

    public string TimerText
    {
        get => _timerText;
        private set => SetProperty(ref _timerText, value);
    }

    public bool IsTimeLow
    {
        get => _isTimeLow;
        private set => SetProperty(ref _isTimeLow, value);
    }

    public int AnsweredCount
    {
        get => _answeredCount;
        private set
        {
            if (SetProperty(ref _answeredCount, value))
            {
                OnPropertyChanged(nameof(ProgressText));
            }
        }
    }

    public int TotalCount { get; }
    public string ProgressText => $"Đã làm {AnsweredCount}/{TotalCount}";
    public bool IsFinished { get; private set; }

    public event Action<QuestionViewModel>? ScrollToQuestionRequested;
    public event Action<QuizResult, TimeSpan>? Finished;

    [RelayCommand]
    private void Submit()
    {
        if (_disposed || IsFinished || _session.IsSubmitted)
            return;

        int unanswered = TotalCount - AnsweredCount;

        string message = unanswered > 0
            ? $"Bạn còn {unanswered} câu chưa làm. Bạn có chắc muốn nộp bài?"
            : "Bạn đã làm hết các câu. Nộp bài ngay bây giờ?";

        if (!_dialogs.Confirm("Nộp bài", message))
            return;

        QuizResult result = _session.Submit();
        IsFinished = true;
        Finished?.Invoke(result, _session.ElapsedTime);
    }

    [RelayCommand]
    private void GoToQuestion(QuestionViewModel question)
    {
        if (question is null)
            return;

        ScrollToQuestionRequested?.Invoke(question);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _session.Tick -= OnSessionTick;
        _session.TimeExpired -= OnSessionTimeExpired;

        foreach (QuestionViewModel question in Questions)
        {
            question.SelectionChanged -= OnQuestionSelectionChanged;
        }

        _session.Dispose();
    }

    /// <summary>"mm:ss", hoặc "h:mm:ss" nếu từ 1 giờ trở lên.</summary>
    internal static string FormatDuration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
            duration = TimeSpan.Zero;

        int totalHours = (int)duration.TotalHours;

        return totalHours >= 1
            ? $"{totalHours}:{duration.Minutes:D2}:{duration.Seconds:D2}"
            : $"{duration.Minutes:D2}:{duration.Seconds:D2}";
    }

    private void OnQuestionSelectionChanged(QuestionViewModel question)
    {
        if (_disposed || IsFinished)
            return;

        _session.SelectAnswer(question.QuestionNumber, question.SelectedKeys);
        AnsweredCount = Questions.Count(q => q.IsAnswered);
    }

    private void OnSessionTick(object? sender, TimeSpan time)
    {
        if (_disposed || IsFinished)
            return;

        UpdateTimer(time);
    }

    private void OnSessionTimeExpired(object? sender, QuizResult result)
    {
        if (_disposed || IsFinished)
            return;

        _dialogs.ShowInfo("Hết giờ", "Đã hết thời gian làm bài. Bài của bạn được nộp tự động.");
        IsFinished = true;
        Finished?.Invoke(result, _session.ElapsedTime);
    }

    private void UpdateTimer(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
            time = TimeSpan.Zero;

        // Đếm ngược làm tròn LÊN theo giây: đồng hồ thật chạy lệch nhịp một chút, làm tròn xuống sẽ
        // nhảy cóc (29:59 rồi 29:57) và hiện 00:00 sớm gần một giây trước khi thực sự hết giờ.
        TimeSpan shown = IsTimed
            ? TimeSpan.FromSeconds(Math.Ceiling(time.TotalSeconds))
            : time;

        TimerText = FormatDuration(shown);
        IsTimeLow = IsTimed && shown <= TimeSpan.FromSeconds(60);
    }
}

// ============================== ResultViewModel ==============================

public partial class ResultViewModel : ObservableObject
{
    private readonly List<ReviewItemViewModel> _allItems;

    [ObservableProperty]
    private bool _showOnlyIncorrect;

    public ResultViewModel(QuizResult result, TimeSpan elapsed)
    {
        ArgumentNullException.ThrowIfNull(result);

        Score = result.Score;
        ScoreText = $"{Score.ToString("0.00", CultureInfo.CurrentCulture)} / 10";
        SummaryText = $"Đúng {result.CorrectCount} · Sai {result.WrongCount} · Bỏ trống {result.BlankCount} (tổng {result.TotalQuestions} câu)";
        ElapsedText = $"Thời gian làm bài: {QuizViewModel.FormatDuration(elapsed)}";

        _allItems = new List<ReviewItemViewModel>(result.ReviewItems.Count);

        for (int i = 0; i < result.ReviewItems.Count; i++)
        {
            _allItems.Add(new ReviewItemViewModel(i + 1, result.ReviewItems[i]));
        }

        VisibleItems = new ObservableCollection<ReviewItemViewModel>(_allItems);
    }

    public double Score { get; }
    public string ScoreText { get; }
    public string SummaryText { get; }
    public string ElapsedText { get; }
    public ObservableCollection<ReviewItemViewModel> VisibleItems { get; }

    public event Action? BackToStartRequested;

    partial void OnShowOnlyIncorrectChanged(bool value)
    {
        VisibleItems.Clear();

        foreach (ReviewItemViewModel item in _allItems)
        {
            if (!value || item.Status != ReviewStatus.Correct)
            {
                VisibleItems.Add(item);
            }
        }
    }

    [RelayCommand]
    private void BackToStart()
    {
        BackToStartRequested?.Invoke();
    }
}

// ============================== StartViewModel ==============================

public partial class StartViewModel : ObservableObject
{
    private readonly IQuizImportService _import;
    private readonly IFileDialogService _files;
    private readonly IDialogService _dialogs;
    private readonly Func<IQuizTimer> _timerFactory;
    private IReadOnlyList<QuizItem> _items = Array.Empty<QuizItem>();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private string _questionsPath = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private string _answersPath = string.Empty;

    [ObservableProperty]
    private bool _isTimedMode;

    [ObservableProperty]
    private int _timeLimitMinutes = 30;

    [ObservableProperty]
    private bool _shuffleQuestions;

    [ObservableProperty]
    private bool _shuffleOptions;

    private bool _hasIssues;
    private bool _hasErrors;
    private string _importSummary = string.Empty;

    public StartViewModel(
        IQuizImportService import,
        IFileDialogService files,
        IDialogService dialogs,
        Func<IQuizTimer> timerFactory)
    {
        _import = import ?? throw new ArgumentNullException(nameof(import));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _timerFactory = timerFactory ?? throw new ArgumentNullException(nameof(timerFactory));
    }

    public ObservableCollection<ImportIssue> Issues { get; } = new();

    public bool HasIssues
    {
        get => _hasIssues;
        private set => SetProperty(ref _hasIssues, value);
    }

    public bool HasErrors
    {
        get => _hasErrors;
        private set => SetProperty(ref _hasErrors, value);
    }

    public string ImportSummary
    {
        get => _importSummary;
        private set => SetProperty(ref _importSummary, value);
    }

    /// <summary>Phát khi người dùng bấm Bắt đầu và phiên thi đã được tạo.</summary>
    public event Action<QuizSessionService>? QuizStarted;

    partial void OnQuestionsPathChanged(string value) => ClearImportState();

    partial void OnAnswersPathChanged(string value) => ClearImportState();

    partial void OnTimeLimitMinutesChanged(int value)
    {
        int clamped = Math.Clamp(value, 1, 600);
        if (clamped != value)
        {
            TimeLimitMinutes = clamped;
        }
    }

    [RelayCommand]
    private void BrowseQuestions()
    {
        string? path = _files.PickDocument("Chọn file câu hỏi (.txt hoặc .docx)");
        if (path is null)
            return;

        QuestionsPath = path;
        if (CanImport())
        {
            Import();
        }
    }

    [RelayCommand]
    private void BrowseAnswers()
    {
        string? path = _files.PickDocument("Chọn file đáp án (.txt hoặc .docx)");
        if (path is null)
            return;

        AnswersPath = path;
        if (CanImport())
        {
            Import();
        }
    }

    private bool CanImport() =>
        !string.IsNullOrWhiteSpace(QuestionsPath) && !string.IsNullOrWhiteSpace(AnswersPath);

    [RelayCommand(CanExecute = nameof(CanImport))]
    private void Import()
    {
        try
        {
            ImportResult result = _import.Import(QuestionsPath, AnswersPath);
            _items = result.Items;

            Issues.Clear();

            // Error trước Warning; trong mỗi nhóm: vấn đề không gắn số câu trước, rồi theo số câu tăng dần.
            IOrderedEnumerable<ImportIssue> sortedIssues = result.Issues
                .OrderBy(i => i.Severity == IssueSeverity.Error ? 0 : 1)
                .ThenBy(i => i.QuestionNumber.HasValue ? 1 : 0)
                .ThenBy(i => i.QuestionNumber ?? 0);

            int errorCount = 0;
            int warningCount = 0;

            foreach (ImportIssue issue in sortedIssues)
            {
                Issues.Add(issue);

                if (issue.Severity == IssueSeverity.Error)
                    errorCount++;
                else
                    warningCount++;
            }

            HasIssues = Issues.Count > 0;
            HasErrors = errorCount > 0;
            ImportSummary = $"Đọc được {_items.Count} câu hợp lệ · {errorCount} lỗi · {warningCount} cảnh báo";
            StartCommand.NotifyCanExecuteChanged();
        }
        catch (Exception ex)
        {
            ClearImportState();
            StartCommand.NotifyCanExecuteChanged();
            _dialogs.ShowError("Lỗi", ex.Message);
        }
    }

    private bool CanStart() => _items.Count >= 1 && !HasErrors;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Start()
    {
        if (!CanStart())
            return;

        QuizMode mode = IsTimedMode ? QuizMode.Timed : QuizMode.Untimed;
        TimeSpan? limit = IsTimedMode ? TimeSpan.FromMinutes(TimeLimitMinutes) : null;

        QuizSessionService session;

        try
        {
            // Cả chế độ không giờ cũng truyền timer để có đồng hồ đếm lên.
            session = new QuizSessionService(
                _items,
                mode,
                limit,
                ShuffleQuestions,
                ShuffleOptions,
                timer: _timerFactory());
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Không thể bắt đầu", ex.Message);
            return;
        }

        QuizStarted?.Invoke(session);
    }

    private void ClearImportState()
    {
        _items = Array.Empty<QuizItem>();
        Issues.Clear();
        HasIssues = false;
        HasErrors = false;
        ImportSummary = string.Empty;
    }
}

// ============================== MainViewModel ==============================

public partial class MainViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly StartViewModel _startViewModel;
    private QuizViewModel? _activeQuiz;
    private ResultViewModel? _activeResult;
    private object _currentViewModel;

    public MainViewModel(
        IQuizImportService import,
        IFileDialogService files,
        IDialogService dialogs,
        Func<IQuizTimer> timerFactory)
    {
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        // Một StartViewModel duy nhất, dùng lại mỗi lần quay về (giữ đường dẫn và tuỳ chọn).
        _startViewModel = new StartViewModel(import, files, dialogs, timerFactory);
        _startViewModel.QuizStarted += OnQuizStarted;
        _currentViewModel = _startViewModel;
    }

    public object CurrentViewModel
    {
        get => _currentViewModel;
        private set => SetProperty(ref _currentViewModel, value);
    }

    /// <summary>Gọi khi cửa sổ sắp đóng. False = huỷ việc đóng.</summary>
    public bool CanCloseWindow()
    {
        if (CurrentViewModel is QuizViewModel { IsFinished: false })
        {
            if (!_dialogs.Confirm("Thoát", "Bài thi đang làm dở sẽ bị mất. Bạn có chắc muốn thoát?"))
                return false;

            CleanupActiveQuiz();
        }

        return true;
    }

    private void OnQuizStarted(QuizSessionService session)
    {
        CleanupActiveQuiz();
        CleanupActiveResult();

        var quiz = new QuizViewModel(session, _dialogs);
        quiz.Finished += OnQuizFinished;
        _activeQuiz = quiz;
        CurrentViewModel = quiz;
    }

    private void OnQuizFinished(QuizResult result, TimeSpan elapsed)
    {
        CleanupActiveQuiz();

        var resultVm = new ResultViewModel(result, elapsed);
        resultVm.BackToStartRequested += OnBackToStartRequested;
        _activeResult = resultVm;
        CurrentViewModel = resultVm;
    }

    private void OnBackToStartRequested()
    {
        CleanupActiveResult();
        CurrentViewModel = _startViewModel;
    }

    private void CleanupActiveQuiz()
    {
        if (_activeQuiz is null)
            return;

        _activeQuiz.Finished -= OnQuizFinished;
        _activeQuiz.Dispose();
        _activeQuiz = null;
    }

    private void CleanupActiveResult()
    {
        if (_activeResult is null)
            return;

        _activeResult.BackToStartRequested -= OnBackToStartRequested;
        _activeResult = null;
    }
}
