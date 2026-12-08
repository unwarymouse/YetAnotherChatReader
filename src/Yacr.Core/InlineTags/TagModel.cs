namespace Yacr.Core.InlineTags;

/// <summary>One piece inside a tag: <c>*a,b,c*</c> has three.</summary>
public abstract record TagPart;

/// <summary>A soundbite name, in the case the chatter typed.</summary>
public sealed record SoundPart(string Name) : TagPart;

/// <summary><c>name:value</c>, or a reserved bare word such as <c>slow</c>
/// or <c>radio</c> (lower-cased, empty value).</summary>
public sealed record DirectivePart(string Name, string Value) : TagPart;

/// <summary><c>/name</c>: revert that cursor.</summary>
public sealed record ClosePart(string Name) : TagPart;

/// <summary>A run of the message: plain text, one tag, or a compound tag.</summary>
public abstract record Segment;

public sealed record TextSegment(string Text) : Segment;

public sealed record TagSegment(TagPart Part) : Segment;

public sealed record CompoundSegment(IReadOnlyList<TagPart> Parts) : Segment;
