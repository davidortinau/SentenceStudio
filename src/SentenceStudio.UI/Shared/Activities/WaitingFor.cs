namespace SentenceStudio.WebUI.Shared.Activities;

/// <summary>The page an activity waits for, whose shape the waiting one has (<see cref="ActivityWaiting"/>).</summary>
public enum WaitingFor
{
    /// <summary>A sentence, and a line to type on.</summary>
    Sentence,

    /// <summary>Words to use, and a line to type on.</summary>
    Words,

    /// <summary>One word, and a line to type on.</summary>
    Word,

    /// <summary>One word, and choices.</summary>
    Choices,

    /// <summary>A large message on the theme's colour, and what comes with it.</summary>
    Chapter,

    /// <summary>One picture with all the room.</summary>
    Picture,

    /// <summary>The learner's pictures.</summary>
    Pictures,

    /// <summary>A text to read.</summary>
    Text,

    /// <summary>A video and its transcript.</summary>
    Video,

    /// <summary>A board of tiles.</summary>
    Tiles,

    /// <summary>Messages from two sides.</summary>
    Messages,

    /// <summary>What was asked before.</summary>
    History,

    /// <summary>Groups of options, and a button to start.</summary>
    Options,

    /// <summary>A card with two answers under it.</summary>
    Card,

    /// <summary>A sentence on a card, and its sound.</summary>
    Sound,

    /// <summary>Today's entry, and the ones before it.</summary>
    Entries,

    /// <summary>What an entry is about, and its text.</summary>
    Entry,

    /// <summary>Cards beside each other.</summary>
    Cards,

    /// <summary>Two words to choose between.</summary>
    Pair,

    /// <summary>Rows to choose from.</summary>
    Rows,
}
