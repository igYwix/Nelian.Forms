namespace Nelian.Forms.Hosting;

/// <summary>What a form needs from its window. Photino in the app, a fake in tests.</summary>
internal interface IFormHost
{
    /// <summary>Delivers a JSON message to the page. Called on the UI thread.</summary>
    void Send(string json);

    void SetTitle(string title);

    void Close();

    void Activate();

    FormWindowState WindowState { get; }

    void SetWindowState(FormWindowState state);

    System.Drawing.Rectangle? Bounds { get; }

    void SetBounds(System.Drawing.Rectangle bounds);

    void SetTopMost(bool on);

    /// <summary>Minimize/maximize boxes, taskbar button, opacity 0..1 (Windows; elsewhere ignored).</summary>
    void SetWindowOptions(bool minimizeBox, bool maximizeBox, bool showInTaskbar, double opacity);

    void SetVisible(bool visible);

    void Flash();

    /// <summary>Starts a native move (2) or resize (10..17, Win32 hit-test codes).</summary>
    void BeginDrag(int hitTest);

    /// <summary>Title bar colours after a theme change.</summary>
    void ApplyTheme(string theme);
}
