using Microsoft.Extensions.Logging.Abstractions;
using WithK.App.Services;
using WithK.App.Shell;
using WithK.App.ViewModels;
using WithK.Application.Abstractions;
using WithK.Application.Analysis;
using WithK.Application.Assistant;
using WithK.TestKit;

namespace WithK.App.Tests;

/// <summary>ViewModels reais sobre o computador fictício.</summary>
internal sealed class TestShell : ILastAnalysisStore, IFolderPicker, IFileRevealer, IDriveSpaceProvider, IClipboardWriter
{
    public const long GB = 1024L * 1024 * 1024;

    public TestShell(FakeSystem? system = null, AssistantSettings? settings = null)
    {
        System = system ?? FakeSystem.Typical();
        Ai.Settings = settings ?? AssistantSettings.Off;
        Selection = new SelectionViewModel(Session);
        Purge = new PurgeViewModel(System.CreatePurger(), Session, System.Clock, NullLogger<PurgeViewModel>.Instance);
        Removal = new RemovalViewModel(System.CreatePlanner(), System.CreateExecutor(), System.CreateRecovery(), System.CreateCatalog(), Purge, Session, Selection, this, System.Clock, NullLogger<RemovalViewModel>.Instance);
        Quarantine = new QuarantineViewModel(System.CreateCatalog(), System.CreateRecovery(), Purge, Session, System.Clock, NullLogger<QuarantineViewModel>.Instance);
        History = new HistoryViewModel(Removal, Purge, Quarantine);
        Assistant = new AssistantViewModel(Ai, Ai, Ai);
        Question = new QuestionViewModel(Assistant, Ai, new PrivateNames(["u"], "PC-TESTE"));
        Results = new ResultsViewModel(Session, Selection, Removal, this, Question, new CopyListViewModel(this, new PrivateNames(["u"], "PC-TESTE")));
        Dashboard = new DashboardViewModel(Session, Results, Quarantine, this, System.Clock);
        Analysis = new AnalysisViewModel(System.CreateRunner(), Session, this, this, new AnalysisDefaults(SyntheticSystem.Profile), NullLogger<AnalysisViewModel>.Instance);
    }

    public FakeSystem System { get; }

    public AnalysisSession Session { get; } = new();

    public SelectionViewModel Selection { get; }

    public FakeAssistant Ai { get; } = new();

    public AssistantViewModel Assistant { get; }

    public QuestionViewModel Question { get; }

    public ResultsViewModel Results { get; }

    public DashboardViewModel Dashboard { get; }

    public RemovalViewModel Removal { get; }

    public HistoryViewModel History { get; }

    public PurgeViewModel Purge { get; }

    public QuarantineViewModel Quarantine { get; }

    public AnalysisViewModel Analysis { get; }

    public AnalysisSummary? Saved { get; private set; }

    public bool SaveFails { get; set; }

    public string? NextFolder { get; set; }

    public bool RevealWorks { get; set; } = true;

    public List<string> Revealed { get; } = [];

    /// <summary>Área de transferência fictícia: os testes nunca mexem na de quem usa o computador.</summary>
    public List<string> Copied { get; } = [];

    public bool ClipboardWorks { get; set; } = true;

    public void Publish(AnalysisReport report) => Session.Publish(report, PreparedItems.Create(report));

    public bool IsElevated { get; set; }

    /// <summary>Janela real, fora da área visível e sem tomar o foco de quem está usando o computador.</summary>
    public ShellWindow Open(double width = 1240, double height = 800)
    {
        var window = new ShellWindow(new ShellViewModel(Dashboard, Analysis, Results, History, Removal, Purge, Assistant) { IsElevated = IsElevated })
        {
            WindowStartupLocation = global::System.Windows.WindowStartupLocation.Manual,
            Left = -20_000,
            Top = -20_000,
            Width = width,
            Height = height,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        return window;
    }

    AnalysisSummary? ILastAnalysisStore.Load() => Saved;

    void ILastAnalysisStore.Save(AnalysisSummary summary) => Saved = SaveFails ? throw new IOException("disco cheio") : summary;

    bool IClipboardWriter.TryCopy(string text)
    {
        if (ClipboardWorks)
            Copied.Add(text);
        return ClipboardWorks;
    }

    string? IFolderPicker.Pick(string title) => NextFolder;

    Task<bool> IFileRevealer.RevealAsync(string path)
    {
        Revealed.Add(path);
        return Task.FromResult(RevealWorks);
    }

    IReadOnlyList<DriveSpace> IDriveSpaceProvider.FixedDrives() =>
        [new(@"C:\", "Sistema", 476 * GB, 38 * GB), new(@"E:\", null, 1863 * GB, 912 * GB)];
}
