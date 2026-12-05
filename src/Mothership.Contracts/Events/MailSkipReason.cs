using System.Text.Json.Serialization;

namespace Mothership.Contracts.Events;

/// <summary>Why a mail was not downloaded. Serialized as its name, for example <c>"TooLarge"</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MailSkipReason>))]
public enum MailSkipReason
{
    /// <summary>The server reported a size above <c>MaxBytes</c>.</summary>
    TooLarge,

    /// <summary>The server did not report a size.</summary>
    SizeUnknown,
}
