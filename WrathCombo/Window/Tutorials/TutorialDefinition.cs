#region

using Dalamud.Interface;
using ECommons.ExcelServices;
using System;
using System.Collections.Generic;

#endregion

namespace WrathCombo.Window;

/// <summary>
///     A tutorial: a titled, ordered set of <see cref="TutorialStep"/>s that
///     <see cref="Tutorial"/> walks the user through. Subclass it and add the
///     instance to <see cref="Tutorial.All"/> to list it on the Tutorials tab.
/// </summary>
internal abstract class TutorialDefinition
{
    /// <summary>A unique, stable ID (used for ImGui IDs).</summary>
    public abstract string Id { get; }

    /// <summary>The icon on the tutorial's card on the Tutorials tab.</summary>
    public abstract FontAwesomeIcon Icon { get; }

    /// <summary>The tutorial's name (read each frame, so it follows the UI language).</summary>
    public abstract string Title { get; }

    /// <summary>A one-line description for its card on the Tutorials tab.</summary>
    public abstract string Description { get; }

    /// <summary>
    ///     Builds the steps, called each time the tutorial starts (so they can
    ///     depend on the player's current job, settings, etc.). Return an empty
    ///     list if the tutorial can't run right now.
    /// </summary>
    public abstract List<TutorialStep> BuildSteps();

    /// <summary>
    ///     Called when the tutorial ends from inside the tutorial: the user
    ///     finished it, or skipped it. Not called if the window was closed
    ///     mid-way.
    /// </summary>
    /// <param name="reachedEnd">The user went through to the last step.</param>
    public virtual void OnEnded(bool reachedEnd) { }

    /// <summary>
    ///     Called whenever the tutorial stops, however it stops (finished,
    ///     ended early, or the window closed), before <see cref="OnEnded"/>.
    ///     For undoing anything the steps changed.
    /// </summary>
    public virtual void OnStopped() { }
}

/// <summary>One step of a tutorial: a coach card, optionally pointing at something.</summary>
internal sealed class TutorialStep
{
    /// <summary>The card's title (read each frame).</summary>
    public required Func<string> Title { get; init; }

    /// <summary>The card's text (read each frame).</summary>
    public required Func<string> Body { get; init; }

    /// <summary>
    ///     What the step spotlights. Empty: the window is dimmed and the card is
    ///     centred. A target not on screen is left out (and the card centred if
    ///     none are).
    /// </summary>
    public TutorialTarget[] Targets { get; init; } = [];

    /// <summary>
    ///     Run when the step is shown (going forward or back), e.g. to open the
    ///     page its targets are on. See <see cref="TutorialActions"/>.
    /// </summary>
    public Action? OnEnter { get; init; }

    /// <summary>Space between a target and its spotlight ring, in unscaled pixels.</summary>
    public float SpotlightPadding { get; init; } = 4f;
}

/// <summary>Something a tutorial step can point at.</summary>
/// <remarks>
///     The things themselves report where they were drawn each frame:
///     <see cref="Tutorial.ReportPreset"/>, <see cref="Tutorial.ReportReplaceIcon"/>
///     and, for anything else, <see cref="Tutorial.ReportAnchor"/>.
/// </remarks>
internal readonly record struct TutorialTarget
{
    public enum TargetKind
    {
        /// <summary>A feature's card on a job page.</summary>
        FeatureCard,

        /// <summary>The first "Replaces" icon on a feature's card.</summary>
        ReplaceIcon,

        /// <summary>Any other UI element, by name.</summary>
        Named,
    }

    public TargetKind Kind { get; private init; }
    public Preset? Preset { get; private init; }
    public string? Name { get; private init; }

    public static TutorialTarget FeatureCard(Preset preset) =>
        new() { Kind = TargetKind.FeatureCard, Preset = preset };

    public static TutorialTarget ReplaceIcon(Preset preset) =>
        new() { Kind = TargetKind.ReplaceIcon, Preset = preset };

    /// <summary>
    ///     A UI element that calls <see cref="Tutorial.ReportAnchor"/> with this
    ///     name. Sidebar entries report as <c>Nav{OpenWindow}</c>, e.g.
    ///     <c>NavSettings</c> (see <see cref="NavItem"/>).
    /// </summary>
    public static TutorialTarget Named(string name) =>
        new() { Kind = TargetKind.Named, Name = name };

    /// <summary>The sidebar entry for a tab.</summary>
    public static TutorialTarget NavItem(OpenWindow tab) => Named($"Nav{tab}");
}

/// <summary>Common <see cref="TutorialStep.OnEnter"/> actions.</summary>
internal static class TutorialActions
{
    /// <summary>Open a config window tab.</summary>
    public static Action OpenTab(OpenWindow tab) => () =>
    {
        if (P.ConfigWindow.OpenWindow != tab)
            P.ConfigWindow.OpenWindow = tab;
        ConfigWindow.ClearAnySearches();
    };

    /// <summary>
    ///     Open the Auto-Rotation tab, on one of its sections or (null) its
    ///     landing page.
    /// </summary>
    public static Action OpenAutoRotation(Tabs.AutoRotationTab.Section? section) => () =>
    {
        OpenTab(OpenWindow.AutoRotation)();
        Tabs.AutoRotationTab.OpenSection = section;
    };

    /// <summary>
    ///     Open the Custom Actions tab, on one of its sections or (null) its
    ///     landing page.
    /// </summary>
    public static Action OpenCustomActions(Tabs.CustomActions.Section? section) => () =>
    {
        OpenTab(OpenWindow.CustomActions)();
        Tabs.CustomActions.OpenSection = section;
    };

    /// <summary>Open a job's PvE features page.</summary>
    public static Action OpenPvEJob(Job job) => () =>
    {
        OpenTab(OpenWindow.PvE)();
        if (FeaturesWindow.OpenJob != job)
            FeaturesWindow.OpenJob = job;
    };
}
