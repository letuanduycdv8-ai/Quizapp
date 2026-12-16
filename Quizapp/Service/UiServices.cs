// File: QuizApp/Services/UiServices.cs

using System.Windows;
using Microsoft.Win32;

namespace QuizApp.Services;

/// <summary>Hộp thoại thông báo/xác nhận. ViewModel chỉ dùng interface này, không gọi MessageBox trực tiếp.</summary>
public interface IDialogService
{
    /// <summary>Hỏi Có/Không. True nếu người dùng chọn Có.</summary>
    bool Confirm(string title, string message);

    void ShowInfo(string title, string message);

    void ShowError(string title, string message);
}

/// <summary>Hộp thoại chọn file.</summary>
public interface IFileDialogService
{
    /// <summary>Chọn một file .txt hoặc .docx. Trả về đường dẫn đầy đủ, hoặc null nếu người dùng huỷ.</summary>
    string? PickDocument(string title);
}

public sealed class DialogService : IDialogService
{
    public bool Confirm(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public void ShowInfo(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowError(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
}

public sealed class FileDialogService : IFileDialogService
{
    public string? PickDocument(string title)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "Tài liệu (*.txt;*.docx)|*.txt;*.docx|Tất cả file (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
