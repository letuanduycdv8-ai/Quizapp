// File: QuizApp/Views/TaskG_ViewsAndConverters.cs
//
// Phần C# của Task G trong MỘT file: 2 converter + code-behind của MainWindow, StartView, QuizView, ResultView.
// XAML (App.xaml, Styles.xaml, 4 view) là file riêng, không nằm trong file này.
// LƯU Ý: không để file .xaml.cs mà Visual Studio tự tạo cho 4 view, vì chúng sẽ trùng với các lớp ở đây.

using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using QuizApp.ViewModels;

namespace QuizApp.Converters
{
    public sealed class InverseBooleanConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is bool flag ? !flag : Binding.DoNothing;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is bool flag ? !flag : Binding.DoNothing;
        }
    }

    public sealed class InverseBooleanToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is true ? Visibility.Collapsed : Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is Visibility visibility ? visibility != Visibility.Visible : Binding.DoNothing;
        }
    }
}

namespace QuizApp.Views
{
    // ---------- MainWindow.xaml.cs ----------
    public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
    {
        public MainWindow()
        {
            InitializeComponent();

            // Đồng bộ giao diện sáng/tối với Windows; Mica chỉ có tác dụng trên Windows 11.
            Wpf.Ui.Appearance.SystemThemeWatcher.Watch(this, Wpf.Ui.Controls.WindowBackdropType.Mica);

            var dialogs = new QuizApp.Services.DialogService();
            var files = new QuizApp.Services.FileDialogService();
            var importer = new QuizApp.Services.QuizImportService(
                new QuizApp.Services.DocumentTextReader(),
                new QuizApp.Services.TextQuestionParser(),
                new QuizApp.Services.AnswerKeyParser());

            DataContext = new MainViewModel(
                importer,
                files,
                dialogs,
                () => new QuizApp.Services.DispatcherTimerAdapter());
        }

        // Việc duy nhất ngoài InitializeComponent: hỏi xác nhận khi đang làm bài dở.
        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            if (DataContext is MainViewModel vm && !vm.CanCloseWindow())
            {
                e.Cancel = true;
            }
        }
    }

    // ---------- StartView.xaml.cs ----------
    public partial class StartView : UserControl
    {
        public StartView()
        {
            InitializeComponent();
        }
    }

    // ---------- QuizView.xaml.cs ----------
    public partial class QuizView : UserControl
    {
        private QuizViewModel? _subscribedViewModel;

        public QuizView()
        {
            InitializeComponent();
            DataContextChanged += QuizView_DataContextChanged;
            Loaded += QuizView_Loaded;
            Unloaded += QuizView_Unloaded;
        }

        private void QuizView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            UpdateSubscription(e.NewValue as QuizViewModel);
        }

        private void QuizView_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateSubscription(DataContext as QuizViewModel);
        }

        private void QuizView_Unloaded(object sender, RoutedEventArgs e)
        {
            UpdateSubscription(null);
        }

        private void UpdateSubscription(QuizViewModel? next)
        {
            if (ReferenceEquals(_subscribedViewModel, next))
            {
                return;
            }

            if (_subscribedViewModel is not null)
            {
                _subscribedViewModel.ScrollToQuestionRequested -= OnScrollToQuestionRequested;
            }

            _subscribedViewModel = next;

            if (_subscribedViewModel is not null)
            {
                _subscribedViewModel.ScrollToQuestionRequested += OnScrollToQuestionRequested;
            }
        }

        // Việc duy nhất ngoài InitializeComponent: cuộn danh sách tới câu được chọn từ bảng điều hướng.
        private void OnScrollToQuestionRequested(QuestionViewModel question)
        {
            QuestionsListBox.ScrollIntoView(question);
        }
    }

    // ---------- ResultView.xaml.cs ----------
    public partial class ResultView : UserControl
    {
        public ResultView()
        {
            InitializeComponent();
        }
    }
}
