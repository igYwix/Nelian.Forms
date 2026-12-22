using System.Text.Json;

namespace Nelian.Forms;

/// <summary>Arguments of every UI event. <see cref="Sender"/> is null for form events (Load, Shown, Closing).</summary>
public class UiEventArgs : EventArgs
{
    public UiEventArgs(Control? sender, string eventName, JsonElement data = default, CancellationToken cancellation = default)
    {
        Sender = sender;
        EventName = eventName;
        Data = data;
        Cancellation = cancellation;
    }

    /// <summary>The control that raised the event.</summary>
    public Control? Sender { get; }

    /// <summary>Event name as in the schema ("Click", "TextChanged"...).</summary>
    public string EventName { get; }

    /// <summary>Raw payload from the page (e.g. { "text": "..." }). Usually the control's own properties are simpler.</summary>
    public JsonElement Data { get; }

    /// <summary>Cancelled when the handler runs longer than <see cref="Form.HandlerTimeout"/> or the form closes.</summary>
    public CancellationToken Cancellation { get; }
}

/// <summary>Arguments of the form's Closing event. Set <see cref="Cancel"/> to keep the window open.</summary>
public sealed class FormClosingEventArgs : UiEventArgs
{
    public FormClosingEventArgs() : base(null, "Closing") { }

    public bool Cancel { get; set; }
}

/// <summary>An exception thrown by an event handler.</summary>
public sealed class HandlerErrorEventArgs : EventArgs
{
    internal HandlerErrorEventArgs(string source, Exception exception)
    {
        Source = source;
        Exception = exception;
    }

    /// <summary>"btnLogin.Click", "Form.Load"...</summary>
    public string Source { get; }

    public Exception Exception { get; }

    /// <summary>Set to true to stop the default report (stderr, and the in-page notice in debug builds).</summary>
    public bool Handled { get; set; }
}
