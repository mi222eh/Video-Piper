using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace VideoPiper.Services;

/// <summary>A CD/DVD drive that can be used to burn a disc.</summary>
/// <param name="MediaState">
/// IMAPI <c>IMAPI_FORMAT2_DATA_MEDIA_STATE</c> value (1 = blank … 8 = no media);
/// -1 when the state could not be read. Mapped to <see cref="CdBurnState"/> by
/// <c>CdBurnHelpers.MapMediaState</c>.
/// </param>
public sealed record CdBurnDriveInfo(int Index, string Name, int MediaState);

/// <summary>
/// Burn-readiness of the drive/media, shown with a Swedish reason while not
/// <see cref="Ready"/>. Derived from the IMAPI media state (see
/// <c>CdBurnHelpers.MapMediaState</c>); the service's pre-flight check remains
/// the authoritative validation at burn start.
/// </summary>
public enum CdBurnState
{
    NoRecorder,
    NoMedia,
    UnsupportedMedia,
    DiscFull,
    DiscReadOnly,
    NotBlank,
    Ready,
}

/// <summary>
/// Progress of a burn: overall percent (0-100), a short Swedish phase label, the
/// current file name, and how many files have been confirmed written.
/// </summary>
public sealed record CdBurnProgress(double Percent, string Phase, string? CurrentFile, int TotalFiles, int CompletedFiles);

/// <summary>Outcome of a burn attempt.</summary>
public sealed record CdBurnResult(bool Success, string? Error);

/// <summary>
/// Contract for burning library audio files to a disc. View models depend on this interface.
/// </summary>
public interface ICdBurnService
{
    /// <summary>Lists the drives that can record a CD/DVD. Never throws.</summary>
    Task<IReadOnlyList<CdBurnDriveInfo>> ListDrivesAsync();

    /// <summary>
    /// Burns the given files to the selected drive. Never throws — failures are reported
    /// via <see cref="CdBurnResult.Error"/>. <paramref name="onProgress"/> fires on the COM
    /// thread; callers must marshal UI updates off it.
    /// </summary>
    Task<CdBurnResult> BurnAsync(
        int driveIndex,
        IReadOnlyList<string> audioFilePaths,
        string discTitle,
        Action<CdBurnProgress> onProgress,
        CancellationToken cancellationToken);
}

#if WINDOWS

/// <summary>
/// IMAPI2-based disc burner. This file contains the hand-written COM interop (a small,
/// focused subset of the classic Interop.cs) for the CD-burning path only.
/// </summary>
public sealed class CdBurnService : ICdBurnService
{
    public async Task<IReadOnlyList<CdBurnDriveInfo>> ListDrivesAsync()
    {
        // IMAPI2 COM objects are not marshalable to arbitrary threads; run the whole
        // COM scan off the caller's thread (UI thread in practice) on a worker.
        return await Task.Run(() => ListDrivesCore());
    }

    private IReadOnlyList<CdBurnDriveInfo> ListDrivesCore()
    {
        try
        {
            var m = new MsftDiscMaster2();
            if (!m.IsSupportedEnvironment)
            {
                return Array.Empty<CdBurnDriveInfo>();
            }

            var drives = new List<CdBurnDriveInfo>();
            for (var i = 0; i < m.Count; i++)
            {
                string recorderId;
                try
                {
                    recorderId = m[i];
                }
                catch
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(recorderId))
                {
                    continue;
                }

                try
                {
                    var r = new MsftDiscRecorder2();
                    r.InitializeDiscRecorder(recorderId);
                    if (!r.DeviceCanLoadMedia)
                    {
                        continue;
                    }

                    var name = FirstNonEmpty(r.ProductId, r.VolumeName) ?? recorderId.Trim();

                    // Read the media state up front (IMAPI_FORMAT2_DATA_MEDIA_STATE)
                    // so the UI can show a per-state reason before any burn starts.
                    // A drive whose state cannot be read is offered but blocked
                    // (unknown media must not be burned).
                    int mediaState = -1;
                    try
                    {
                        var fmt = new MsftDiscFormat2Data();
                        fmt.Recorder = r;
                        fmt.ClientName = "Video Piper";
                        mediaState = fmt.CurrentMediaStatus;
                    }
                    catch
                    {
                        // Unknown state — the VM blocks the burn with a reason.
                    }

                    drives.Add(new CdBurnDriveInfo(i, name, mediaState));
                }
                catch
                {
                    // A drive that cannot be initialized (not fitted, busy, or unsupported)
                    // is simply not offered.
                    continue;
                }
            }
            return drives;
        }
        catch (Exception ex)
        {
            Log.For(typeof(CdBurnService)).LogWarning(ex, "Kunde inte läsa upptagare");
            return Array.Empty<CdBurnDriveInfo>();
        }
    }

    public async Task<CdBurnResult> BurnAsync(
        int driveIndex,
        IReadOnlyList<string> audioFilePaths,
        string discTitle,
        Action<CdBurnProgress> onProgress,
        CancellationToken cancellationToken)
    {
        string stagingFolder = string.Empty;
        try
        {
            if (audioFilePaths is null || audioFilePaths.Count == 0)
            {
                return new CdBurnResult(false, "Välj minst en låt att bränna.");
            }

            foreach (var file in audioFilePaths)
            {
                if (!File.Exists(file))
                {
                    return new CdBurnResult(false, "En av filerna finns inte längre på disk.");
                }
            }

            long totalBytes = 0;
            foreach (var file in audioFilePaths)
            {
                totalBytes += new FileInfo(file).Length;
            }

            // Pre-flight COM check (off the caller's thread): validate the drive, recorder,
            // and that the disc is blank; returns the free space in bytes. This runs BEFORE
            // any files are copied, so an unusable or full disc fails fast.
            long freeSpaceBytes;
            try
            {
                freeSpaceBytes = await Task.Run(() => PreflightCheck(driveIndex));
            }
            catch (Exception ex)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return new CdBurnResult(false, "Avbrutet.");
                }
                return new CdBurnResult(false, UiErrors.FromException(ex, "Brännningen misslyckades."));
            }

            if (totalBytes > freeSpaceBytes)
            {
                return new CdBurnResult(false, "Filerna överstiger det lediga utrymmet på skivan.");
            }

            var stagingRoot = SafeWorkingDirectory.Resolve(null);
            stagingFolder = Path.Combine(stagingRoot, "videopiper-burn-" + Guid.NewGuid().ToString("N"));

            // The stage copy adds the full selection to the temp drive before any
            // optical work; refuse up front instead of failing mid-copy.
            var freeOnStagingDrive = CdBurnHelpers.GetAvailableFreeSpace(stagingRoot);
            if (freeOnStagingDrive is null || freeOnStagingDrive.Value < totalBytes)
            {
                return new CdBurnResult(false, freeOnStagingDrive is { } s
                    ? $"Inte tillräckligt med ledigt utrymme på {stagingRoot} ({CdBurnHelpers.FormatFileSize(totalBytes)} krävs, {CdBurnHelpers.FormatFileSize(s)} ledigt)."
                    : $"Kunde inte kontrollera det lediga utrymmet på {stagingRoot}.");
            }

            Directory.CreateDirectory(stagingFolder);

            // Copy the selected files into a staging folder so IMAPI2 can AddTree from it.
            // Filenames keep their extensions; the disc reads them as data files.
            var copiedCount = 0;
            try
            {
                foreach (var src in audioFilePaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var dst = Path.Combine(stagingFolder, Path.GetFileName(src));
                    File.Copy(src, dst, overwrite: true);
                    copiedCount++;
                    onProgress(new CdBurnProgress(0, "Kopierar…", Path.GetFileName(src), audioFilePaths.Count, copiedCount));
                }
            }
            catch (OperationCanceledException)
            {
                return new CdBurnResult(false, "Avbrutet.");
            }
            catch (Exception ex)
            {
                // The finally below removes the partial staging folder.
                Log.For(typeof(CdBurnService)).LogError(ex, "Staging-kopieringen misslyckades");
                var failingFile = copiedCount < audioFilePaths.Count
                    ? Path.GetFileName(audioFilePaths[copiedCount])
                    : "okänd fil";
                return new CdBurnResult(false, $"Kunde inte förbereda filerna ({failingFile}).");
            }

            // Capture COM objects on the calling thread; IMAPI2 is not thread-safe for the
            // same instance across threads, but the single writer is used on this thread.
            await Task.Run(() =>
            {
                var m = new MsftDiscMaster2();
                if (!m.IsSupportedEnvironment)
                {
                    throw new InvalidOperationException("Brännning stöds inte på den här datorn (IMAPI2 saknas).");
                }

                string recorderId = m[driveIndex];
                var r = new MsftDiscRecorder2();
                r.InitializeDiscRecorder(recorderId);

                var fmt = new MsftDiscFormat2Data();
                fmt.Recorder = r;
                fmt.ClientName = "Video Piper";

                if (fmt.IsRecorderSupported(r) <= 0)
                {
                    throw new InvalidOperationException("Upptagaren stöder inte brännning av data-CD.");
                }
                if (!fmt.IsCurrentMediaSupported(r))
                {
                    throw new InvalidOperationException("Media i upptagaren stöds inte för brännning.");
                }

                var image = new MsftFileSystemImage();
                image.VolumeName = CdBurnHelpers.SanitizeDiscName(discTitle);
                image.FileSystemsToCreate = FsiFileSystems.FsiFileSystemISO9660;
                image.FreeMediaBlocks = fmt.FreeSectorsOnMedia;
                image.Root.AddTree(stagingFolder, false);

                var result = image.CreateResultImage();
                try
                {
                    string sinkText = string.Empty;
                    fmt.Update += (sender, args) =>
                    {
                        if (args is not IDiscFormat2DataEventArgs e)
                        {
                            return;
                        }

                        var percent = 0.0;
                        if (e.SectorCount > 0)
                        {
                            percent = Math.Clamp((double)(e.LastWrittenLba - e.StartLba) / e.SectorCount * 100.0, 0.0, 100.0);
                        }

                        var action = e.CurrentAction switch
                        {
                            IMAPI_FORMAT2_DATA_WRITE_ACTION.IMAPI_FORMAT2_DATA_WRITE_ACTION_WRITING_DATA => "Skriver…",
                            IMAPI_FORMAT2_DATA_WRITE_ACTION.IMAPI_FORMAT2_DATA_WRITE_ACTION_FINALIZATION => "Avslutar…",
                            IMAPI_FORMAT2_DATA_WRITE_ACTION.IMAPI_FORMAT2_DATA_WRITE_ACTION_COMPLETED => "Klar",
                            IMAPI_FORMAT2_DATA_WRITE_ACTION.IMAPI_FORMAT2_DATA_WRITE_ACTION_VALIDATING_MEDIA => "Kontrollerar…",
                            IMAPI_FORMAT2_DATA_WRITE_ACTION.IMAPI_FORMAT2_DATA_WRITE_ACTION_FORMATTING_MEDIA => "Formaterar…",
                            IMAPI_FORMAT2_DATA_WRITE_ACTION.IMAPI_FORMAT2_DATA_WRITE_ACTION_INITIALIZING_HARDWARE => "Förbereder…",
                            IMAPI_FORMAT2_DATA_WRITE_ACTION.IMAPI_FORMAT2_DATA_WRITE_ACTION_CALIBRATING_POWER => "Kalibrerar…",
                            IMAPI_FORMAT2_DATA_WRITE_ACTION.IMAPI_FORMAT2_DATA_WRITE_ACTION_VERIFYING => "Verifierar…",
                            _ => "Bränner…",
                        };

                        if (percent >= 100.0)
                        {
                            action = "Klar";
                        }

                        if (e.CurrentAction == IMAPI_FORMAT2_DATA_WRITE_ACTION.IMAPI_FORMAT2_DATA_WRITE_ACTION_COMPLETED)
                        {
                            percent = 100.0;
                        }

                        sinkText = action;
                        onProgress(new CdBurnProgress(percent, action, null, audioFilePaths.Count, copiedCount));
                    };

                    cancellationToken.Register(() =>
                    {
                        try { fmt.CancelWrite(); } catch { }
                    });

                    fmt.Write(result.ImageStream);
                }
                finally
                {
                    // Best effort: release the image; COM disposes on finalizer.
                    try { Marshal.ReleaseComObject(result); } catch { }
                }
            }, cancellationToken);

            if (cancellationToken.IsCancellationRequested)
            {
                return new CdBurnResult(false, "Avbrutet.");
            }
            return new CdBurnResult(true, null);
        }
        catch (Exception ex)
        {
            if (ex is OperationCanceledException || ex.InnerException is OperationCanceledException)
            {
                return new CdBurnResult(false, "Avbrutet.");
            }
            if (cancellationToken.IsCancellationRequested)
            {
                return new CdBurnResult(false, "Avbrutet.");
            }
            Log.For(typeof(CdBurnService)).LogError(ex, "Brännningen misslyckades");
            return new CdBurnResult(false, UiErrors.FromException(ex, "Brännningen misslyckades."));
        }
        finally
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(stagingFolder) && Directory.Exists(stagingFolder))
                {
                    Directory.Delete(stagingFolder, recursive: true);
                }
            }
            catch
            {
                // Best effort.
            }
        }
    }

    private static long PreflightCheck(int driveIndex)
    {
        var m = new MsftDiscMaster2();
        if (!m.IsSupportedEnvironment)
        {
            throw new InvalidOperationException("Brännning stöds inte på den här datorn (IMAPI2 saknas).");
        }

        string recorderId = m[driveIndex];
        var r = new MsftDiscRecorder2();
        r.InitializeDiscRecorder(recorderId);

        var fmt = new MsftDiscFormat2Data();
        fmt.Recorder = r;
        fmt.ClientName = "Video Piper";

        if (fmt.IsRecorderSupported(r) <= 0)
        {
            throw new InvalidOperationException("Upptagaren stöder inte brännning av data-CD.");
        }
        if (!fmt.IsCurrentMediaSupported(r))
        {
            throw new InvalidOperationException("Media i upptagaren stöds inte för brännning.");
        }
        if (!fmt.MediaPhysicallyBlank && !fmt.MediaHeuristicallyBlank)
        {
            throw new InvalidOperationException("Media i upptagaren är inte blank.");
        }

        return (long)fmt.FreeSectorsOnMedia * 2048;
    }

    private static string? FirstNonEmpty(string? a, string? b)
        => !string.IsNullOrWhiteSpace(a) ? a : (!string.IsNullOrWhiteSpace(b) ? b : null);
}

// ============================================================================
// Hand-written IMAPI2 COM interop.
// ============================================================================

[Flags]
internal enum FsiFileSystems
{
    FsiFileSystemNone = 0,
    FsiFileSystemISO9660 = 1,
    FsiFileSystemJoliet = 2,
    FsiFileSystemUDF = 4,
    FsiFileSystemUnknown = 0x40000000
}

internal enum IMAPI_FORMAT2_DATA_WRITE_ACTION
{
    IMAPI_FORMAT2_DATA_WRITE_ACTION_VALIDATING_MEDIA = 0,
    IMAPI_FORMAT2_DATA_WRITE_ACTION_FORMATTING_MEDIA = 1,
    IMAPI_FORMAT2_DATA_WRITE_ACTION_INITIALIZING_HARDWARE = 2,
    IMAPI_FORMAT2_DATA_WRITE_ACTION_CALIBRATING_POWER = 3,
    IMAPI_FORMAT2_DATA_WRITE_ACTION_WRITING_DATA = 4,
    IMAPI_FORMAT2_DATA_WRITE_ACTION_FINALIZATION = 5,
    IMAPI_FORMAT2_DATA_WRITE_ACTION_COMPLETED = 6,
    IMAPI_FORMAT2_DATA_WRITE_ACTION_VERIFYING = 7
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FNonExtensible | TypeLibTypeFlags.FOleAutomation | TypeLibTypeFlags.FDispatchable)]
[Guid("2735413C-7F64-5B0F-8F00-5D77AFBE261E")]
internal interface DDiscFormat2DataEvents
{
    [DispId(0x200)]
    [MethodImpl(MethodImplOptions.InternalCall, MethodCodeType = MethodCodeType.Runtime)]
    void Update([In, MarshalAs(UnmanagedType.IDispatch)] object sender, [In, MarshalAs(UnmanagedType.IDispatch)] object progress);
}

[ComVisible(false)]
[ComEventInterface(typeof(DDiscFormat2DataEvents), typeof(DiscFormat2Data_EventProvider))]
[TypeLibType(TypeLibTypeFlags.FHidden)]
internal interface DiscFormat2Data_Event
{
    event DiscFormat2Data_EventHandler Update;
}

[ClassInterface(ClassInterfaceType.None)]
internal sealed class DiscFormat2Data_EventProvider : DiscFormat2Data_Event, IDisposable
{
    private Hashtable m_aEventSinkHelpers = new Hashtable();
    private IConnectionPoint m_connectionPoint = null!;

    public DiscFormat2Data_EventProvider(object pointContainer)
    {
        lock (this)
        {
            var eventsGuid = typeof(DDiscFormat2DataEvents).GUID;
            var connectionPointContainer = pointContainer as IConnectionPointContainer;
            if (connectionPointContainer is null)
            {
                throw new InvalidOperationException("Object är inte en IConnectionPointContainer.");
            }
            connectionPointContainer.FindConnectionPoint(ref eventsGuid, out m_connectionPoint);
        }
    }

    public event DiscFormat2Data_EventHandler Update
    {
        add
        {
            lock (this)
            {
                var helper = new DiscFormat2Data_SinkHelper(value);
                int cookie;
                m_connectionPoint.Advise(helper, out cookie);
                helper.Cookie = cookie;
                m_aEventSinkHelpers[helper.UpdateDelegate] = helper;
            }
        }
        remove
        {
            lock (this)
            {
                if (m_aEventSinkHelpers[value] is DiscFormat2Data_SinkHelper helper)
                {
                    m_connectionPoint.Unadvise(helper.Cookie);
                    m_aEventSinkHelpers.Remove(helper.UpdateDelegate);
                }
            }
        }
    }

    ~DiscFormat2Data_EventProvider() => Cleanup();

    public void Dispose()
    {
        Cleanup();
        GC.SuppressFinalize(this);
    }

    private void Cleanup()
    {
        Monitor.Enter(this);
        try
        {
            foreach (DiscFormat2Data_SinkHelper helper in m_aEventSinkHelpers.Values)
            {
                m_connectionPoint.Unadvise(helper.Cookie);
            }
            m_aEventSinkHelpers.Clear();
            Marshal.ReleaseComObject(m_connectionPoint);
        }
        catch (SynchronizationLockException)
        {
            return;
        }
        finally
        {
            Monitor.Exit(this);
        }
    }
}

[ClassInterface(ClassInterfaceType.None)]
[TypeLibType(TypeLibTypeFlags.FHidden)]
internal sealed class DiscFormat2Data_SinkHelper : DDiscFormat2DataEvents
{
    private int m_dwCookie;
    private DiscFormat2Data_EventHandler m_UpdateDelegate;

    internal DiscFormat2Data_SinkHelper(DiscFormat2Data_EventHandler eventHandler)
    {
        if (eventHandler == null)
            throw new ArgumentNullException("EventHandler");
        m_dwCookie = 0;
        m_UpdateDelegate = eventHandler;
    }

    public void Update(object sender, object args)
    {
        m_UpdateDelegate(sender, args);
    }

    public int Cookie
    {
        get => m_dwCookie;
        set => m_dwCookie = value;
    }

    public DiscFormat2Data_EventHandler UpdateDelegate
    {
        get => m_UpdateDelegate;
        set => m_UpdateDelegate = value;
    }
}

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate void DiscFormat2Data_EventHandler([In, MarshalAs(UnmanagedType.IDispatch)] object sender, [In, MarshalAs(UnmanagedType.IDispatch)] object progress);

[ComImport]
[TypeLibType(TypeLibTypeFlags.FDual | TypeLibTypeFlags.FDispatchable | TypeLibTypeFlags.FNonExtensible)]
[Guid("27354130-7F64-5B0F-8F00-5D77AFBE261E")]
internal interface IDiscMaster2
{
    [DispId(-4), TypeLibFunc((short)0x41)]
    IEnumerator GetEnumerator();

    [DispId(0)]
    string this[int index] { get; }

    [DispId(1)]
    int Count { get; }

    [DispId(2)]
    bool IsSupportedEnvironment { get; }
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FDual | TypeLibTypeFlags.FDispatchable | TypeLibTypeFlags.FNonExtensible)]
[Guid("27354133-7F64-5B0F-8F00-5D77AFBE261E")]
internal interface IDiscRecorder2
{
    [DispId(0x100)]
    void EjectMedia();

    [DispId(0x101)]
    void CloseTray();

    [DispId(0x102)]
    void AcquireExclusiveAccess(bool force, string clientName);

    [DispId(0x103)]
    void ReleaseExclusiveAccess();

    [DispId(0x105)]
    void EnableMcn();

    [DispId(0x106)]
    void InitializeDiscRecorder(string recorderUniqueId);

    [DispId(0)]
    string ActiveDiscRecorder { get; }

    [DispId(0x201)]
    string VendorId { get; }

    [DispId(0x202)]
    string ProductId { get; }

    [DispId(0x203)]
    string ProductRevision { get; }

    [DispId(0x204)]
    string VolumeName { get; }

    [DispId(0x206)]
    bool DeviceCanLoadMedia { get; }

    [DispId(0x207)]
    int LegacyDeviceNumber { get; }
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FDual | TypeLibTypeFlags.FDispatchable | TypeLibTypeFlags.FNonExtensible)]
[Guid("27354153-9F64-5B0F-8F00-5D77AFBE261E")]
internal interface IDiscFormat2Data
{
    [DispId(0x800)]
    long IsRecorderSupported(IDiscRecorder2 recorder);

    [DispId(0x801)]
    bool IsCurrentMediaSupported(IDiscRecorder2 recorder);

    [DispId(0x700)]
    bool MediaPhysicallyBlank { get; }

    [DispId(0x701)]
    bool MediaHeuristicallyBlank { get; }

    [DispId(0x100)]
    IDiscRecorder2 Recorder { set; get; }

    [DispId(0x101)]
    bool BufferUnderrunFreeDisabled { set; get; }

    [DispId(0x106)]
    int CurrentMediaStatus { get; }

    [DispId(0x108)]
    int TotalSectorsOnMedia { get; }

    [DispId(0x109)]
    int FreeSectorsOnMedia { get; }

    [DispId(0x10a)]
    int NextWritableAddress { get; }

    [DispId(0x10d)]
    bool ForceMediaToBeClosed { set; get; }

    [DispId(0x110)]
    string ClientName { set; get; }

    [DispId(0x200)]
    void Write(IStream data);

    [DispId(0x201)]
    void CancelWrite();
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FDual | TypeLibTypeFlags.FDispatchable | TypeLibTypeFlags.FNonExtensible)]
[Guid("2735414C-7F64-5B0F-8F00-5D77AFBE261E")]
internal interface IDiscFormat2DataEventArgs
{
    [DispId(0x100)]
    int StartLba { get; }

    [DispId(0x101)]
    int SectorCount { get; }

    [DispId(0x102)]
    int LastReadLba { get; }

    [DispId(0x103)]
    int LastWrittenLba { get; }

    [DispId(0x106)]
    int TotalSystemBuffer { get; }

    [DispId(0x107)]
    int UsedSystemBuffer { get; }

    [DispId(0x108)]
    int FreeSystemBuffer { get; }

    [DispId(0x300)]
    int ElapsedTime { get; }

    [DispId(0x301)]
    int RemainingTime { get; }

    [DispId(0x302)]
    int TotalTime { get; }

    [DispId(0x303)]
    IMAPI_FORMAT2_DATA_WRITE_ACTION CurrentAction { get; }
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FDual | TypeLibTypeFlags.FDispatchable | TypeLibTypeFlags.FNonExtensible)]
[Guid("2C941FE1-975B-59BE-A960-9A2A262853A5")]
internal interface IFileSystemImage
{
    [DispId(0)]
    IFsiDirectoryItem Root { get; }

    [DispId(1)]
    int SessionStartBlock { get; set; }

    [DispId(2)]
    int FreeMediaBlocks { get; set; }

    [DispId(3)]
    int UsedBlocks { get; }

    [DispId(4)]
    string VolumeName { get; set; }

    [DispId(7)]
    int FileCount { get; }

    [DispId(8)]
    int DirectoryCount { get; }

    [DispId(9)]
    string WorkingDirectory { get; set; }

    [DispId(11)]
    bool StrictFileSystemCompliance { get; set; }

    [DispId(13)]
    FsiFileSystems FileSystemsToCreate { get; set; }

    [DispId(15)]
    IFileSystemImageResult CreateResultImage();
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FDual | TypeLibTypeFlags.FDispatchable | TypeLibTypeFlags.FNonExtensible)]
[Guid("2C941FD8-975B-59BE-A960-9A2A262853A5")]
internal interface IFileSystemImageResult
{
    [DispId(1)]
    IStream ImageStream { get; }

    [DispId(3)]
    int TotalBlocks { get; }

    [DispId(4)]
    int BlockSize { get; }
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FDual | TypeLibTypeFlags.FDispatchable | TypeLibTypeFlags.FNonExtensible)]
[Guid("2C941FDC-975B-59BE-A960-9A2A262853A5")]
internal interface IFsiDirectoryItem
{
    [DispId(1)]
    int Count { get; }

    [DispId(30)]
    void AddDirectory(string path);

    [DispId(0x20)]
    void AddTree(string sourceDirectory, bool includeBaseDirectory);

    [DispId(0x21)]
    void Add(IFsiItem item);
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FDual | TypeLibTypeFlags.FDispatchable | TypeLibTypeFlags.FNonExtensible)]
[Guid("2C941FD9-975B-59BE-A960-9A2A262853A5")]
internal interface IFsiItem
{
    [DispId(11)]
    string Name { get; }

    [DispId(12)]
    string FullPath { get; }
}

[ComImport]
[Guid("2C941FDC-975B-59BE-A960-9A2A262853A5")]
[CoClass(typeof(FsiDirectoryItemClass))]
internal interface FsiDirectoryItem : IFsiDirectoryItem
{
}

[ComImport]
[ClassInterface(ClassInterfaceType.None)]
[Guid("2C941FC8-975B-59BE-A960-9A2A262853A5")]
internal class FsiDirectoryItemClass
{
}

[ComImport]
[Guid("2C941FDB-975B-59BE-A960-9A2A262853A5")]
[CoClass(typeof(FsiFileItemClass))]
internal interface FsiFileItem : IFsiItem
{
}

[ComImport]
[ClassInterface(ClassInterfaceType.None)]
[Guid("2C941FC7-975B-59BE-A960-9A2A262853A5")]
internal class FsiFileItemClass
{
}

[ComImport]
[Guid("2C941FE1-975B-59BE-A960-9A2A262853A5")]
[CoClass(typeof(MsftFileSystemImageClass))]
internal interface MsftFileSystemImage : IFileSystemImage
{
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FCanCreate)]
[Guid("2C941FC5-975B-59BE-A960-9A2A262853A5")]
[ClassInterface(ClassInterfaceType.None)]
internal class MsftFileSystemImageClass
{
}

[ComImport]
[Guid("2C941FD8-975B-59BE-A960-9A2A262853A5")]
[CoClass(typeof(FileSystemImageResultClass))]
internal interface FileSystemImageResult : IFileSystemImageResult
{
}

[ComImport]
[ClassInterface(ClassInterfaceType.None)]
[Guid("2C941FCC-975B-59BE-A960-9A2A262853A5")]
internal class FileSystemImageResultClass
{
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FCanCreate)]
[Guid("2735412E-7F64-5B0F-8F00-5D77AFBE261E")]
[ClassInterface(ClassInterfaceType.None)]
internal class MsftDiscMaster2Class
{
}

[ComImport]
[Guid("2735412D-7F64-5B0F-8F00-5D77AFBE261E")]
[TypeLibType(TypeLibTypeFlags.FCanCreate)]
[ClassInterface(ClassInterfaceType.None)]
internal class MsftDiscRecorder2Class
{
}

[ComImport]
[ComSourceInterfaces("DDiscFormat2DataEvents\0")]
[Guid("2735412A-7F64-5B0F-8F00-5D77AFBE261E")]
[TypeLibType(TypeLibTypeFlags.FCanCreate), ClassInterface(ClassInterfaceType.None)]
internal class MsftDiscFormat2DataClass
{
}

[ComImport]
[Guid("27354130-7F64-5B0F-8F00-5D77AFBE261E")]
[CoClass(typeof(MsftDiscMaster2Class))]
internal interface MsftDiscMaster2 : IDiscMaster2
{
}

[ComImport]
[Guid("27354133-7F64-5B0F-8F00-5D77AFBE261E")]
[CoClass(typeof(MsftDiscRecorder2Class))]
internal interface MsftDiscRecorder2 : IDiscRecorder2
{
}

[ComImport]
[Guid("27354153-9F64-5B0F-8F00-5D77AFBE261E")]
[CoClass(typeof(MsftDiscFormat2DataClass))]
internal interface MsftDiscFormat2Data : IDiscFormat2Data, DiscFormat2Data_Event
{
}

[ComImport]
[Guid("0000000C-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IStream
{
    [DispId(0)]
    void Read([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] buffer, int offset, int size);

    [DispId(1)]
    int Write([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] buffer, int offset, int size);

    [DispId(2)]
    void Seek(long position, int origin, [MarshalAs(UnmanagedType.LPStruct)] out long newPosition);

    [DispId(3)]
    void SetSize(long newSize);

    [DispId(4)]
    void CopyTo([In, MarshalAs(UnmanagedType.Interface)] IStream targetStream, long contentOffset, long contentSize);

    [DispId(5)]
    void Commit(int commitFlags);

    [DispId(6)]
    void Revert();

    [DispId(7)]
    void LockRegion(long offset, long size, int lockType);

    [DispId(8)]
    void UnlockRegion(long offset, long size, int lockType);

    [DispId(9)]
    void Stat([MarshalAs(UnmanagedType.LPStruct)] out STATSTG pstatstg, int statFlag);

    [DispId(10)]
    void Clone(out IStream pstm);
}

internal struct STATSTG
{
    [MarshalAs(UnmanagedType.LPWStr)]
    public string pwcsName;
    public uint type;
    public long cbSize;
    public _LARGE_INTEGER mtime;
    public _LARGE_INTEGER ctime;
    public _LARGE_INTEGER atime;
    public uint grfMode;
    public uint grfLocksSupported;
    public Guid clsid;
    public uint grfStateBits;
    public uint reserved;
}

internal struct _LARGE_INTEGER
{
    public long QuadPart;
}

[ComImport]
[Guid("0000000C-0000-0000-C000-000000000046")]
[CoClass(typeof(FsiStreamClass))]
internal interface FsiStream : IStream
{
}

[ComImport]
[ClassInterface(ClassInterfaceType.None)]
[Guid("2C941FCD-975B-59BE-A960-9A2A262853A5")]
internal class FsiStreamClass
{
}

#endif

#if !WINDOWS

/// <summary>
/// Non-Windows stub: no burning support (IMAPI2 is Windows-only). Returning an empty list
/// keeps the burn UI visible but clearly disabled.
/// </summary>
public sealed class CdBurnService : ICdBurnService
{
    public Task<IReadOnlyList<CdBurnDriveInfo>> ListDrivesAsync()
        => Task.FromResult<IReadOnlyList<CdBurnDriveInfo>>(Array.Empty<CdBurnDriveInfo>());

    public Task<CdBurnResult> BurnAsync(
        int driveIndex,
        IReadOnlyList<string> audioFilePaths,
        string discTitle,
        Action<CdBurnProgress> onProgress,
        CancellationToken cancellationToken)
        => Task.FromResult(new CdBurnResult(false, "Brännning stöds endast på Windows."));
}

#endif
