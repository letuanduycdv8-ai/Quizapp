// File: QuizApp/Services/IQuizTimer.cs

using System;
using System.Windows.Threading;

namespace QuizApp.Services;

/// <summary>
/// Nguồn "nhịp" cho phiên thi. Tên IQuizTimer (không phải ITimer) để không đụng
/// System.Threading.ITimer của .NET 8 (namespace này được using ngầm trong project WPF).
/// Nhịp chỉ dùng để cập nhật giao diện và kiểm tra hết giờ; thời gian thật lấy từ TimeProvider.
/// </summary>
public interface IQuizTimer
{
    TimeSpan Interval { get; set; }
    event EventHandler? Tick;
    void Start();
    void Stop();
}

public sealed class DispatcherTimerAdapter : IQuizTimer
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Normal);

    public TimeSpan Interval
    {
        get => _timer.Interval;
        set => _timer.Interval = value;
    }

    public event EventHandler? Tick
    {
        add => _timer.Tick += value;
        remove => _timer.Tick -= value;
    }

    public void Start() => _timer.Start();

    public void Stop() => _timer.Stop();
}
