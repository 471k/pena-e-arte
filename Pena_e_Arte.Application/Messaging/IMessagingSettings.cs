namespace Pena_e_Arte.Application.Messaging;

/// <summary>Switches for messages, read from the <c>Messaging</c> config section. Holds no secret.</summary>
public interface IMessagingSettings
{
    /// <summary>Whether photos can be sent in messages. <c>Messaging:PhotosEnabled</c>; <b>false unless set</b>: an
    /// environment turns it on only once its Privacy Policy names photos in messages. Photos already sent still open.</summary>
    bool PhotosEnabled { get; }
}
