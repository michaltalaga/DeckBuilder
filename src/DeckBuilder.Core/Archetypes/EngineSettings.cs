namespace DeckBuilder.Core.Archetypes;

/// <summary>Tunable constants of the engine, compiled from config/settings.yaml into the index meta file.</summary>
public sealed class EngineSettings
{
    public FeasibilitySettings Feasibility { get; set; } = new();
    public AssemblySettings Assembly { get; set; } = new();
    public CoherenceSettings Coherence { get; set; } = new();
}

public sealed class FeasibilitySettings
{
    public double EngineWeight { get; set; } = 0.35;
    public double PayoffWeight { get; set; } = 0.20;
    public double FuelWeight { get; set; } = 0.20;
    public double SupportWeight { get; set; } = 0.10;
    public double DepthWeight { get; set; } = 0.10;
    public double ManaWeight { get; set; } = 0.05;
    public int EngineCopiesNorm { get; set; } = 8;
    public int PayoffCopiesNorm { get; set; } = 8;
    public int FuelCopiesNorm { get; set; } = 16;
    public int RemovalCopiesNorm { get; set; } = 6;
    public int DepthCardsNorm { get; set; } = 36;
    public int DualCopiesNorm { get; set; } = 4;
    public double TwoColorManaBase { get; set; } = 0.7;
    public double ThreeColorManaBase { get; set; } = 0.5;
}

public sealed class AssemblySettings
{
    public double LandIntercept { get; set; } = 17;
    public double LandSlope { get; set; } = 2.2;
    public int FillerMaxMv { get; set; } = 3;
    public int MinSourcesPerColor { get; set; } = 3;
    public int DoublePipSourcesWarning { get; set; } = 8;
    public int RunnersUp { get; set; } = 3;
    /// <summary>Nonbasic lands never fill the last N land slots, so basics keep colors honest.</summary>
    public int NonbasicReserve { get; set; } = 4;
    public double EnterTappedPenalty { get; set; } = 0.5;
    /// <summary>Mana value assigned to X spells for curve buckets.</summary>
    public int XSpellMv { get; set; } = 3;
}

public sealed class CoherenceSettings
{
    public double Synergy { get; set; } = 0.5;
    public double EngineDensity { get; set; } = 0.2;
    public double CurveFit { get; set; } = 0.2;
    public double ManaQuality { get; set; } = 0.1;
    public int EngineCopiesNorm { get; set; } = 8;
    public int SourcesNorm { get; set; } = 8;
}
