#region

using Dalamud.Interface.Utility.Raii;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WrathCombo.Resources.Localization.UI.MainWindow;
using WrathCombo.Services;

#endregion

namespace WrathCombo.Window;

/// <summary>
///     Runs tutorials (<see cref="TutorialDefinition"/>): each step can
///     spotlight parts of the config window (dimming the rest) with a coach
///     card beside it explaining what they are. Also offers every user the
///     <see cref="GettingStartedTutorial"/> once, the first time the plugin
///     loads (opening the window to do so).
/// </summary>
/// <remarks>
///     A tutorial is a modal popup laid over the config window, so the window
///     can't be clicked while it runs. The things steps point at report where
///     they were drawn each frame (<see cref="ReportPreset"/>,
///     <see cref="ReportReplaceIcon"/>, <see cref="ReportAnchor"/>); a step
///     whose targets aren't on screen shows its card centred instead.
/// </remarks>
internal static class Tutorial
{
    /// <summary>Every tutorial, in the order the Tutorials tab lists them.</summary>
    public static readonly IReadOnlyList<TutorialDefinition> All =
    [
        GettingStartedTutorial.Instance,
        AutoRotationTutorial.Instance,
        CustomActionsTutorial.Instance,
    ];

    private const string PopupId = "##WrathTutorial";

    private static TutorialDefinition? _tutorial;
    private static List<TutorialStep> _steps = [];
    private static int _index;

    /// <summary>Showing the offer of the getting-started tour (before any steps).</summary>
    private static bool _offering;

    private static bool _openRequested;
    private static bool _offerChecked;

    /// <summary>Whether a tutorial (or the offer of one) is showing.</summary>
    public static bool Active => _offering || _tutorial is not null;

    private static TutorialStep? CurrentStep =>
        _tutorial is not null && _index >= 0 && _index < _steps.Count ? _steps[_index] : null;

    private static TutorialTarget[] CurrentTargets => CurrentStep?.Targets ?? [];

    #region Starting and ending

    /// <summary>
    ///     Call once at plugin load: the first time, opens the window so the
    ///     tour can be offered (see <see cref="ShouldOffer" />).
    /// </summary>
    public static void OnPluginLoaded()
    {
        if (ShouldOffer())
            P.ConfigWindow.IsOpen = true;
    }

    /// <summary>Start a tutorial from its first step (opening the window if needed).</summary>
    public static void Start(TutorialDefinition tutorial)
    {
        P.ConfigWindow.IsOpen = true;
        _offerChecked = true;
        if (Begin(tutorial))
            _openRequested = true;
    }

    /// <summary>Builds the tutorial's steps and shows the first; false if it has none.</summary>
    private static bool Begin(TutorialDefinition tutorial)
    {
        var steps = tutorial.BuildSteps();
        if (steps.Count == 0)
            return false;

        if (!Active)
            _dimFade = 0f;
        _offering = false;
        _tutorial = tutorial;
        _steps = steps;
        Go(0);

        if (Service.Configuration.TutorialsStarted.Add(tutorial.Id))
            Service.Configuration.Save();
        return true;
    }

    /// <summary>Whether the user has gone through this tutorial to the end.</summary>
    public static bool IsFinished(TutorialDefinition tutorial) =>
        Service.Configuration.TutorialsFinished.Contains(tutorial.Id);

    /// <summary>
    ///     Whether the user has never started this tutorial (the tour also
    ///     counts as started if it was taken before this was tracked).
    /// </summary>
    public static bool IsNew(TutorialDefinition tutorial) =>
        !Service.Configuration.TutorialsStarted.Contains(tutorial.Id) &&
        !(tutorial is GettingStartedTutorial && Service.Configuration.TutorialCompleted);

    /// <summary>
    ///     Whether to offer the tour: once to every user, the first time the
    ///     plugin loads, unless they have already taken it (or asked never to
    ///     be offered it).
    /// </summary>
    private static bool ShouldOffer()
    {
        var config = Service.Configuration;
        return !config.TutorialNeverAsk && !config.TutorialOffered && !config.TutorialCompleted;
    }

    private static void Go(int index)
    {
        _index = index;
        _scrollStartFrame = ImGui.GetFrameCount();
        _scrollUntilFrame = _scrollStartFrame + ScrollSettleFrames;
        _cardHeight = 0f;
        _steps[index].OnEnter?.Invoke();
    }

    private static void Next()
    {
        if (_index + 1 >= _steps.Count)
        {
            // A little celebration on the Tutorials tab: confetti bursts from
            // the tutorial's card as its check mark pops in
            if (_tutorial is not null)
            {
                FinishedAt[_tutorial.Id] = ImGui.GetTime();
                _confettiFor = _tutorial.Id;
            }

            End(reachedEnd: true);
            // Finishing leads back to the list of tutorials, to pick another
            TutorialActions.OpenTab(OpenWindow.Tutorials)();
            return;
        }

        Go(_index + 1);
    }

    private static void Back()
    {
        if (_index > 0)
            Go(_index - 1);
    }

    /// <summary>The user finished or skipped the tutorial (or dismissed the offer).</summary>
    private static void End(bool reachedEnd)
    {
        var tutorial = _tutorial;
        if (reachedEnd && tutorial is not null &&
            Service.Configuration.TutorialsFinished.Add(tutorial.Id))
            Service.Configuration.Save();
        Clear();
        tutorial?.OnEnded(reachedEnd);
        if (ImGui.IsPopupOpen(PopupId))
            ImGui.CloseCurrentPopup();
    }

    private static void Clear()
    {
        _tutorial?.OnStopped();
        _offering = false;
        _tutorial = null;
        _steps = [];
        _index = 0;
        _holes.Clear();
    }

    /// <summary>The window closed mid-tutorial: drop it (it can be restarted).</summary>
    public static void OnWindowClosed() => Clear();

    #endregion

    #region Anchors (reported by what the steps point at)

    private readonly record struct Anchor(Vector2 Min, Vector2 Max, int Frame);

    private static readonly Dictionary<TutorialTarget, Anchor> Anchors = [];

    /// <summary>
    ///     Keep scrolling to a step's target until this frame. Cards below the
    ///     view haven't been measured yet (they're drawn at a guessed height),
    ///     so the first scroll lands short: as the cards above are measured the
    ///     target moves, and scrolling again each frame follows it until the
    ///     layout settles.
    /// </summary>
    private static int _scrollUntilFrame = -1;

    /// <summary>
    ///     Frames to keep following a step's target once it is in place (and at
    ///     first). While the target isn't in place yet, following continues
    ///     (see <see cref="ScrollTargetAt" />), up to <see cref="ScrollMaxFrames" />.
    /// </summary>
    private const int ScrollSettleFrames = 30;

    /// <summary>The longest a step keeps scrolling to its target (about five seconds).</summary>
    private const int ScrollMaxFrames = 300;

    private static int _scrollStartFrame = -1;

    /// <summary>The frame a scroll was last asked for (at most one a frame: the topmost target).</summary>
    private static int _scrolledFrame = -1;

    /// <summary>
    ///     A scroll target was drawn with its top at <paramref name="top" />, in
    ///     a scrolling area from <paramref name="viewTop" /> that is
    ///     <paramref name="viewHeight" /> tall. Until its top is in the upper
    ///     half of the view, keep following it: cards measured on the way change
    ///     where it ends up, so a fixed number of frames can stop short.
    /// </summary>
    public static void ScrollTargetAt(Preset preset, float top, float viewTop, float viewHeight)
    {
        if (TargetPresets.FirstOrDefault() != preset)
            return;

        var frame = ImGui.GetFrameCount();
        if (frame > _scrollUntilFrame)
            return;

        var inPlace = top >= viewTop && top <= viewTop + viewHeight * 0.5f;
        if (!inPlace)
            _scrollUntilFrame = Math.Min(
                Math.Max(_scrollUntilFrame, frame + ScrollSettleFrames),
                _scrollStartFrame + ScrollMaxFrames);
    }

    /// <summary>Whether to scroll now: still settling, and not yet this frame.</summary>
    private static bool TakeScroll()
    {
        var frame = ImGui.GetFrameCount();
        if (frame > _scrollUntilFrame || frame == _scrolledFrame)
            return false;
        _scrolledFrame = frame;
        return true;
    }

    /// <summary>The presets whose cards the current step needs on screen.</summary>
    private static IEnumerable<Preset> TargetPresets => CurrentTargets
        .Where(t => t.Kind is TutorialTarget.TargetKind.FeatureCard or TutorialTarget.TargetKind.ReplaceIcon)
        .Select(t => t.Preset!.Value);

    /// <summary>
    ///     True when the feature card about to be drawn is the first of the
    ///     ones the current step points at, so the caller can scroll to it
    ///     (each frame for a moment after the step opens, see
    ///     <see cref="_scrollUntilFrame" />).
    /// </summary>
    public static bool ShouldScrollTo(Preset preset) =>
        TargetPresets.Contains(preset) && TakeScroll();

    /// <summary>
    ///     True when the anchor about to be reported is the current step's
    ///     first target, so the caller can scroll to it (each frame for a
    ///     moment after the step opens, like <see cref="ShouldScrollTo" />).
    /// </summary>
    public static bool ShouldScrollToAnchor(string name) =>
        CurrentTargets.FirstOrDefault() is { Kind: TutorialTarget.TargetKind.Named } first &&
        first.Name == name && TakeScroll();

    /// <summary>Whether the job page should be on its main tab of features.</summary>
    public static bool WantsMainFeatureTab => TargetPresets.Any();

    /// <summary>A top-level feature card was drawn at this screen rectangle.</summary>
    public static void ReportPreset(Preset preset, Vector2 min, Vector2 max) =>
        Report(TutorialTarget.FeatureCard(preset), min, max);

    /// <summary>A feature's first "Replaces" icon was drawn at this screen rectangle.</summary>
    public static void ReportReplaceIcon(Preset preset, Vector2 min, Vector2 max) =>
        Report(TutorialTarget.ReplaceIcon(preset), min, max);

    /// <summary>
    ///     A UI element a step can point at with <see cref="TutorialTarget.Named"/>
    ///     was drawn at this screen rectangle.
    /// </summary>
    public static void ReportAnchor(string name, Vector2 min, Vector2 max) =>
        Report(TutorialTarget.Named(name), min, max);

    private static void Report(TutorialTarget target, Vector2 min, Vector2 max)
    {
        if (CurrentTargets.Contains(target))
            Anchors[target] = new Anchor(min, max, ImGui.GetFrameCount());
    }

    /// <summary>
    ///     Where the current step's targets are on screen: those drawn this
    ///     frame, with a little breathing room.
    /// </summary>
    private static List<(Vector2 Min, Vector2 Max)> TargetRects()
    {
        if (CurrentStep is not { } step)
            return [];

        var frame = ImGui.GetFrameCount();
        var pad = new Vector2(Theme.Px(step.SpotlightPadding));
        return step.Targets
            .Where(t => Anchors.TryGetValue(t, out var a) && a.Frame >= frame - 1)
            .Select(t => (Anchors[t].Min - pad, Anchors[t].Max + pad))
            .ToList();
    }

    #endregion

    #region Spotlight check (Debug tab)

    /// <summary>A tutorial step whose spotlight targets weren't all drawn.</summary>
    public readonly record struct SpotlightProblem(
        string Tutorial, int Step, string StepTitle, string[] Missing);

    private sealed class SpotlightCheck
    {
        public readonly Queue<(TutorialDefinition Tutorial, List<TutorialStep> Steps, int Index)> Queue = new();
        public readonly List<SpotlightProblem> Problems = [];
        public int Checked;
        public int Frames = -1;
    }

    private static SpotlightCheck? _spotlightCheck;

    /// <summary>The problems found by the last spotlight check (null if none has run).</summary>
    public static IReadOnlyList<SpotlightProblem>? SpotlightProblems { get; private set; }

    /// <summary>How many steps the last spotlight check went through.</summary>
    public static int SpotlightStepsChecked { get; private set; }

    public static bool SpotlightCheckRunning => _spotlightCheck is not null;

    /// <summary>
    ///     Steps through every tutorial without showing it, checking each
    ///     step's spotlight targets get drawn (they report where they were
    ///     drawn, which UI changes can quietly break). Results in
    ///     <see cref="SpotlightProblems" />; the window returns to
    ///     <paramref name="returnTo" /> when done.
    /// </summary>
    public static void StartSpotlightCheck(OpenWindow returnTo)
    {
        if (Active)
            return;

        var check = new SpotlightCheck();
        foreach (var tutorial in All)
        {
            var steps = tutorial.BuildSteps();
            for (var i = 0; i < steps.Count; i++)
                if (steps[i].Targets.Length > 0)
                    check.Queue.Enqueue((tutorial, steps, i));
        }
        _spotlightReturnTo = returnTo;
        _spotlightCheck = check;
    }

    private static OpenWindow _spotlightReturnTo;

    /// <summary>Frames to give a step's page to draw (and scroll to) its targets.</summary>
    private const int SpotlightCheckFrames = ScrollMaxFrames;

    private static void TickSpotlightCheck(Vector2 windowMin, Vector2 windowMax)
    {
        var check = _spotlightCheck!;

        // Start the next step: open its page the way the tutorial would
        if (check.Frames < 0)
        {
            if (!check.Queue.TryPeek(out var next))
            {
                FinishSpotlightCheck();
                return;
            }
            if (_tutorial != next.Tutorial)
            {
                Clear();   // (restores anything the previous tutorial changed)
                _tutorial = next.Tutorial;
                _steps = next.Steps;
            }
            Go(next.Index);
            check.Frames = 0;
            return;
        }

        // Wait until every target has been drawn in view (as the spotlight
        // needs it: inside the window, more than a sliver), or give up
        var frame = ImGui.GetFrameCount();
        var minSide = Theme.Px(12f);
        string? Why(TutorialTarget t)
        {
            if (!Anchors.TryGetValue(t, out var a))
                return "never drawn";
            if (a.Frame < frame - 1)
                return $"not drawn for {frame - a.Frame} frames";
            var min = Vector2.Clamp(a.Min, windowMin, windowMax);
            var max = Vector2.Clamp(a.Max, windowMin, windowMax);
            if (max.X - min.X >= minSide && max.Y - min.Y >= minSide)
                return null;
            return a.Max.Y <= windowMin.Y || a.Min.Y >= windowMax.Y || a.Max.X <= windowMin.X || a.Min.X >= windowMax.X
                ? $"drawn off screen (top {a.Min.Y - windowMin.Y:0}px, bottom {a.Max.Y - windowMin.Y:0}px; window {windowMax.Y - windowMin.Y:0}px tall)"
                : $"only a sliver in view ({max.X - min.X:0}x{max.Y - min.Y:0}px)";
        }

        var missing = CurrentTargets
            .Select(t => (Target: t, Why: Why(t)))
            .Where(x => x.Why is not null)
            .ToArray();
        if (missing.Length > 0 && ++check.Frames < SpotlightCheckFrames)
            return;

        var (tutorial, steps, index) = check.Queue.Dequeue();
        check.Checked++;
        if (missing.Length > 0)
            check.Problems.Add(new SpotlightProblem(tutorial.Title, index + 1, steps[index].Title(),
                missing.Select(x => (x.Target.Kind switch
                {
                    TutorialTarget.TargetKind.Named => x.Target.Name!,
                    var kind => $"{kind} {x.Target.Preset}",
                }) + $": {x.Why}, after {check.Frames} frames").ToArray()));
        check.Frames = -1;
    }

    private static void FinishSpotlightCheck()
    {
        SpotlightProblems = _spotlightCheck!.Problems;
        SpotlightStepsChecked = _spotlightCheck.Checked;
        _spotlightCheck = null;
        Clear();
        TutorialActions.OpenTab(_spotlightReturnTo)();
    }

    #endregion

    #region Drawing

    /// <summary>The spotlight holes as drawn (they glide towards the targets).</summary>
    private static readonly List<(Vector2 Min, Vector2 Max)> _holes = [];
    private static float _holeAlpha;
    private static float _cardHeight;

    private static bool HasHoles => _holes.Count > 0;

    /// <summary>The smallest rectangle around every hole.</summary>
    private static (Vector2 Min, Vector2 Max) HoleBounds() => (
        _holes.Aggregate(new Vector2(float.MaxValue), (m, h) => Vector2.Min(m, h.Min)),
        _holes.Aggregate(new Vector2(float.MinValue), (m, h) => Vector2.Max(m, h.Max)));

    /// <summary>
    ///     Draw the running tutorial, if any (and offer the tour, the first time
    ///     the window is drawn this session, if it is due). Call every frame
    ///     from inside the config window, after its contents, passing that
    ///     window's position and size.
    /// </summary>
    public static void Draw(Vector2 windowPos, Vector2 windowSize)
    {
        if (_spotlightCheck is not null)
        {
            TickSpotlightCheck(windowPos, windowPos + windowSize);
            return;
        }

        if (!_offerChecked)
        {
            _offerChecked = true;
            if (ShouldOffer())
            {
                _dimFade = 0f;
                _offering = true;
                _openRequested = true;

                // Offered once: "Not now" means not on later loads either
                Service.Configuration.TutorialOffered = true;
                Service.Configuration.Save();
            }
        }

        if (!Active)
            return;

        if (_openRequested)
        {
            _openRequested = false;
            ImGui.OpenPopup(PopupId);
        }

        ImGui.SetNextWindowPos(windowPos);
        ImGui.SetNextWindowSize(windowSize);
        using var styles = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero)
            .Push(ImGuiStyleVar.WindowBorderSize, 0f)
            .Push(ImGuiStyleVar.WindowRounding, 0f);
        // The dim is drawn here, around the spotlight, instead of ImGui's
        // full-screen modal dim
        using var colours = ImRaii.PushColor(ImGuiCol.ModalWindowDimBg, Vector4.Zero);

        if (!ImGui.BeginPopupModal(PopupId,
                ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
                ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings))
        {
            // Closed from outside (e.g. the window was collapsed)
            if (!_openRequested)
                Clear();
            return;
        }

        try
        {
            var windowMax = windowPos + windowSize;
            DrawSpotlight(windowPos, windowMax);
            DrawCard(windowPos, windowMax);
        }
        finally
        {
            ImGui.EndPopup();
        }
    }

    /// <summary>
    ///     Dims the config window except for the targets, which get a soft
    ///     accent ring each. The holes glide between steps.
    /// </summary>
    private static void DrawSpotlight(Vector2 min, Vector2 max)
    {
        var draw = ImGui.GetWindowDrawList();

        // The dim fades in when the tutorial (or the offer of one) appears
        _dimFade = Anim.Reduced ? 1f : Math.Min(1f, _dimFade + ImGui.GetIO().DeltaTime / DimFadeSeconds);
        var dimColour = new Vector4(0f, 0f, 0f, 0.62f * _dimFade);
        var dim = Theme.U32(dimColour);

        // Keep the holes inside the window. A target that is (still) scrolled
        // out of view clamps to a sliver on the edge: leave it out until the
        // scroll brings it in.
        var minSide = Theme.Px(12f);
        var targets = TargetRects()
            .Select(t => (Min: Vector2.Clamp(t.Min, min, max), Max: Vector2.Clamp(t.Max, min, max)))
            .Where(t => t.Max.X - t.Min.X >= minSide && t.Max.Y - t.Min.Y >= minSide)
            .OrderBy(t => t.Min.Y)
            .ToList();

        if (targets.Count == 0)
        {
            _holes.Clear();
            _holeAlpha = 0f;
        }
        else if (_holes.Count != targets.Count || Anim.Reduced)
        {
            // A different number of targets: jump straight to them
            _holes.Clear();
            _holes.AddRange(targets);
        }
        else
        {
            var k = Anim.Step(12f);
            for (var i = 0; i < targets.Count; i++)
                _holes[i] = (Vector2.Lerp(_holes[i].Min, targets[i].Min, k),
                    Vector2.Lerp(_holes[i].Max, targets[i].Max, k));
        }

        if (!HasHoles)
        {
            draw.AddRectFilled(min, max, dim);
            return;
        }
        _holeAlpha = Anim.Reduced ? 1f : Math.Min(1f, _holeAlpha + Anim.Step(10f));

        // Dim around the bounds of all the holes...
        var holes = _holes;
        var (bMin, bMax) = HoleBounds();
        draw.AddRectFilled(min, new Vector2(max.X, bMin.Y), dim);
        draw.AddRectFilled(new Vector2(min.X, bMax.Y), max, dim);
        draw.AddRectFilled(new Vector2(min.X, bMin.Y), new Vector2(bMin.X, bMax.Y), dim);
        draw.AddRectFilled(new Vector2(bMax.X, bMin.Y), new Vector2(max.X, bMax.Y), dim);

        // ...then inside them: beside each hole, and in the gaps between
        // holes (sorted top to bottom)
        for (var i = 0; i < holes.Count; i++)
        {
            var (hMin, hMax) = holes[i];
            if (hMin.X > bMin.X)
                draw.AddRectFilled(new Vector2(bMin.X, hMin.Y), new Vector2(hMin.X, hMax.Y), dim);
            if (hMax.X < bMax.X)
                draw.AddRectFilled(new Vector2(hMax.X, hMin.Y), new Vector2(bMax.X, hMax.Y), dim);
            if (i + 1 < holes.Count && holes[i + 1].Min.Y > hMax.Y)
                draw.AddRectFilled(new Vector2(bMin.X, hMax.Y), new Vector2(bMax.X, holes[i + 1].Min.Y), dim);
        }

        // A gentle pulse on the rings draws the eye without being busy
        var pulse = Anim.Reduced
            ? 1f
            : 0.75f + 0.25f * MathF.Sin((float)ImGui.GetTime() * 3.2f);
        foreach (var (hMin, hMax) in _holes)
            Widgets.GradientOutline(hMin, hMax, Theme.Px(Theme.Radius.Md),
                Theme.Px(2f), _holeAlpha * pulse);
    }

    /// <summary>Seconds the dim takes to fade in.</summary>
    private const float DimFadeSeconds = 0.3f;

    /// <summary>How far the dim has faded in (0 to 1), from when the tutorial appeared.</summary>
    private static float _dimFade;

    /// <summary>
    ///     The coach card: placed beside the spotlight where it fits (centred
    ///     when there is nothing to point at), with the step's text and buttons.
    /// </summary>
    private static void DrawCard(Vector2 min, Vector2 max)
    {
        var margin = Theme.Px(Theme.Space.Lg);
        var width = Math.Min(Theme.Px(380f), max.X - min.X - margin * 2f);
        var height = _cardHeight > 0f ? _cardHeight : Theme.Px(170f);
        var size = new Vector2(width, height);
        var pos = PlaceCard(size, min, max, margin);

        ImGui.SetCursorScreenPos(pos);
        Widgets.Shadow(ImGui.GetWindowDrawList(), pos, pos + size, Theme.Px(Theme.Radius.Lg), 2f);

        var pad = Theme.Px(Theme.Space.Lg);
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Surface)
                   .Push(ImGuiCol.Border, Theme.BorderStrong))
        using (ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, Theme.Px(Theme.Radius.Lg))
                   .Push(ImGuiStyleVar.ChildBorderSize, 1f)
                   .Push(ImGuiStyleVar.WindowPadding, new Vector2(pad)))
        {
            using var card = ImRaii.Child("##tutorialCard", size, true,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse |
                ImGuiWindowFlags.AlwaysUseWindowPadding);
            if (!card)
                return;

            var step = CurrentStep;
            var (title, body) = step is not null
                ? (step.Title(), step.Body())
                : (MainWindowUI.Tutorial_Offer_Title, MainWindowUI.Tutorial_Offer_Body);

            // "2 of 5" above the title
            if (step is not null)
                Widgets.MutedText(string.Format(MainWindowUI.Tutorial_StepOf, _index + 1, _steps.Count));

            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Accent))
                ImGui.TextUnformatted(title);
            ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Xs)));
            ImGui.TextWrapped(body);
            ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Sm)));

            var keys = PollKeys();
            if (step is null)
                DrawOfferButtons(keys);
            else
                DrawStepButtons(keys);

            // How to get around with the keyboard (faint, below the buttons)
            if (step is not null && _tutorial is not null)
            {
                ImGui.Dummy(new Vector2(0, Theme.Px(Theme.Space.Xs)));
                Widgets.Divider();
                using (ImRaii.PushColor(ImGuiCol.Text, Theme.TextFaint))
                    ImGui.TextWrapped(MainWindowUI.Tutorial_KeysHint);
            }

            // Measure for next frame (the child can't auto-size its height)
            var measured = ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + pad;
            if (Math.Abs(measured - _cardHeight) > 0.5f)
                _cardHeight = measured;
        }
    }

    private static Vector2 PlaceCard(Vector2 size, Vector2 min, Vector2 max, float margin)
    {
        var centred = (min + max) / 2f - size / 2f;
        if (!HasHoles)
            return centred;

        // Beside the bounds of all the holes
        var (holeMin, holeMax) = HoleBounds();

        float ClampX(float x) => Math.Clamp(x, min.X + margin, max.X - margin - size.X);
        float ClampY(float y) => Math.Clamp(y, min.Y + margin, max.Y - margin - size.Y);

        // Below, above, right, left of the spotlight, whichever fits first
        if (holeMax.Y + margin + size.Y <= max.Y - margin)
            return new Vector2(ClampX(holeMin.X), holeMax.Y + margin);
        if (holeMin.Y - margin - size.Y >= min.Y + margin)
            return new Vector2(ClampX(holeMin.X), holeMin.Y - margin - size.Y);
        if (holeMax.X + margin + size.X <= max.X - margin)
            return new Vector2(holeMax.X + margin, ClampY(holeMin.Y));
        if (holeMin.X - margin - size.X >= min.X + margin)
            return new Vector2(holeMin.X - margin - size.X, ClampY(holeMin.Y));

        // A big target: sit in the bottom-right corner, over it
        return max - size - new Vector2(margin);
    }

    private static void DrawOfferButtons(Keys keys)
    {
        if (PrimaryButton(MainWindowUI.Tutorial_TakeTour) || keys.Enter)
        {
            if (!Begin(GettingStartedTutorial.Instance))
                End(reachedEnd: false);
            return;
        }

        ImGui.SameLine();
        if (ImGui.Button(MainWindowUI.Tutorial_NotNow) || keys.Escape)
        {
            End(reachedEnd: false);
            return;
        }

        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero))
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.TextMuted))
            if (ImGui.Button(MainWindowUI.Tutorial_NeverAsk))
            {
                Service.Configuration.TutorialNeverAsk = true;
                Service.Configuration.Save();
                End(reachedEnd: false);
            }
    }

    private static void DrawStepButtons(Keys keys)
    {
        var last = _index == _steps.Count - 1;

        // Skip on the left (not on the last step: Finish does the same)
        if (!last)
        {
            using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero))
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.TextMuted))
                if (ImGui.Button(MainWindowUI.Tutorial_Skip))
                {
                    End(reachedEnd: false);
                    return;
                }
        }
        if (keys.Escape)
        {
            // (on the last step, the same as Finish)
            if (last)
                Next();
            else
                End(reachedEnd: false);
            return;
        }

        // Back and Next/Finish on the right
        var style = ImGui.GetStyle();
        var nextLabel = last ? MainWindowUI.Tutorial_Finish : MainWindowUI.Tutorial_Next;
        var nextWidth = ImGui.CalcTextSize(nextLabel).X + style.FramePadding.X * 2f;
        var backWidth = _index > 0
            ? ImGui.CalcTextSize(MainWindowUI.Tutorial_Back).X + style.FramePadding.X * 2f + style.ItemSpacing.X
            : 0f;
        var right = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;

        if (!last)
            ImGui.SameLine();
        ImGui.SetCursorPosX(right - nextWidth - backWidth);

        if (_index > 0)
        {
            if (ImGui.Button(MainWindowUI.Tutorial_Back) || keys.Back)
            {
                Back();
                return;
            }
            ImGui.SameLine();
        }

        if (PrimaryButton(nextLabel) || keys.Next)
            Next();
    }

    /// <summary>The tutorial just finished, whose card the confetti bursts from.</summary>
    private static string? _confettiFor;

    /// <summary>
    ///     The Tutorials tab drew a tutorial's card at this rectangle: if that
    ///     tutorial was just finished, the confetti bursts from it (once).
    /// </summary>
    public static void TutorialCardDrawn(TutorialDefinition tutorial, Vector2 min, Vector2 max)
    {
        if (_confettiFor != tutorial.Id)
            return;
        _confettiFor = null;
        Effects.Confetti((min + max) / 2f);
    }

    /// <summary>When (ImGui time) each tutorial was finished this session.</summary>
    private static readonly Dictionary<string, double> FinishedAt = [];

    /// <summary>
    ///     The scale of a tutorial's check mark on the Tutorials tab: it pops
    ///     in (overshooting a little) just after the tutorial is finished, and
    ///     is 1 otherwise.
    /// </summary>
    public static float BadgePop(TutorialDefinition tutorial)
    {
        if (Anim.Reduced || !FinishedAt.TryGetValue(tutorial.Id, out var at))
            return 1f;

        // A short pause while the tab appears, then an ease-out-back
        const float delay = 0.15f, duration = 0.45f;
        var t = (float)((ImGui.GetTime() - at - delay) / duration);
        if (t <= 0f)
            return 0f;
        if (t >= 1f)
            return 1f;
        const float c1 = 2.2f, c3 = c1 + 1f;
        var u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    /// <summary>The tutorial's keyboard shortcuts pressed this frame.</summary>
    /// <param name="Next">Right arrow, Space or Enter: the next step (Finish on the last).</param>
    /// <param name="Back">Left arrow: the previous step.</param>
    /// <param name="Enter">Enter alone (accepts the offer of the tour).</param>
    /// <param name="Escape">Escape: ends the tutorial (or declines the offer).</param>
    private readonly record struct Keys(bool Next, bool Back, bool Enter, bool Escape);

    /// <summary>
    ///     Reads the shortcuts from the operating system, as ImGui only gets
    ///     key presses while it wants the keyboard (see
    ///     <see cref="ConfigWindow.OsChordPressed"/>). Only while the tutorial
    ///     has focus, and then it takes the keyboard from the game so Space
    ///     and the arrows don't also jump or move the character. Call once a
    ///     frame (every key is read, to keep track of presses).
    /// </summary>
    private static Keys PollKeys()
    {
        var focused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        if (focused)
            ImGui.SetNextFrameWantCaptureKeyboard(true);

        bool Pressed(string name, int virtualKey) =>
            ConfigWindow.OsChordPressed($"tutorial{name}", virtualKey) && focused;

        // (read separately, not short-circuited, so each key's state is kept)
        var right = Pressed("Right", 0x27);
        var left = Pressed("Left", 0x25);
        var space = Pressed("Space", 0x20);
        var enter = Pressed("Enter", 0x0D);
        var escape = Pressed("Escape", 0x1B);

        return new Keys(right || space || enter, left, enter, escape);
    }

    /// <summary>A button in the accent colour, for the step's main action.</summary>
    private static bool PrimaryButton(string label)
    {
        using var colours = ImRaii.PushColor(ImGuiCol.Button, Theme.Accent)
            .Push(ImGuiCol.ButtonHovered, Theme.AccentHover)
            .Push(ImGuiCol.ButtonActive, Theme.AccentActive)
            .Push(ImGuiCol.Text, Theme.Bg);
        return ImGui.Button(label);
    }

    #endregion
}
