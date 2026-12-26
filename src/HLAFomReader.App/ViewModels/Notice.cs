using System;

namespace HLAFomReader.App.ViewModels;

/// <summary>A short account of what just happened, shown in passing.</summary>
/// <param name="Text">What happened, such as "Harbour was registered".</param>
/// <param name="ActionLabel">The label of a next step to offer, or null for none.</param>
/// <param name="Action">What that next step does.</param>
public sealed record Notice(string Text, string? ActionLabel = null, Action? Action = null);
