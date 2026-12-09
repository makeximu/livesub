using System.ComponentModel;

namespace LiveSub;

public sealed class HistoryItem : INotifyPropertyChanged
{
    private string _chinese;
    private string _english;

    public HistoryItem(string time, string english, string chinese)
    {
        Time = time;
        _english = english;
        _chinese = chinese;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Time { get; }
    // 流式识别的最终原文可能修订此前的草稿。
    public string English
    {
        get => _english;
        set
        {
            if (_english == value) return;
            _english = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(English)));
        }
    }
    public bool Final { get; set; }

    public string Chinese
    {
        get => _chinese;
        set
        {
            if (_chinese == value) return;
            _chinese = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Chinese)));
        }
    }
}
