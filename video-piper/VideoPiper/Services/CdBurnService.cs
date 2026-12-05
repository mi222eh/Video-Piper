using System.Collections;
using System.Diagnostics;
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
    private readonly ISystemService _system;

    public CdBurnService(ISystemService system)
    {
        _system = system;
    }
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

            // Resolve the app-managed ffmpeg (the app owns its binaries; system PATH is
            // intentionally not used). The audio CD path decodes every source file to
            // 44.1 kHz / 16-bit / stereo PCM with it (#44).
            var status = await _system.CheckToolsAsync().ConfigureAwait(false);
            if (!status.Ffmpeg.Available || status.Ffmpeg.Path is not { } ffmpegPath)
            {
                return new CdBurnResult(false, "ffmpeg finns inte — kan inte förbereda ljud för audio-CD.");
            }

            // Decode each source file to PCM (off the UI thread), tracking per-file
            // progress (#48). The staging folder holds the temp WAVs; it is removed in
            // the finally below.
            var stagingRoot = SafeWorkingDirectory.Resolve(null);
            stagingFolder = Path.Combine(stagingRoot, "videopiper-burn-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stagingFolder);

            var trackPcm = new List<byte[]>(audioFilePaths.Count);
            var fileNames = new List<string>(audioFilePaths.Count);
            try
            {
                for (var i = 0; i < audioFilePaths.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var src = audioFilePaths[i];
                    var name = Path.GetFileName(src);
                    fileNames.Add(name);

                    // Per-file decode progress (#48): "Avkodar… — N/M"
                    onProgress(new CdBurnProgress(
                        Percent: (double)i / audioFilePaths.Count * 100.0,
                        Phase: "Avkodar…",
                        CurrentFile: name,
                        TotalFiles: audioFilePaths.Count,
                        CompletedFiles: i));

                    var wavPath = await DecodeToPcmWavAsync(src, ffmpegPath, cancellationToken).ConfigureAwait(false);
                    var pcm = ReadPcmPaddedToFrame(wavPath);
                    trackPcm.Add(pcm);

                    onProgress(new CdBurnProgress(
                        Percent: (double)(i + 1) / audioFilePaths.Count * 100.0,
                        Phase: "Avkodat",
                        CurrentFile: name,
                        TotalFiles: audioFilePaths.Count,
                        CompletedFiles: i + 1));
                }
            }
            catch (OperationCanceledException)
            {
                return new CdBurnResult(false, "Avbrutet.");
            }
            catch (Exception ex)
            {
                Log.For(typeof(CdBurnService)).LogError(ex, "Avkodningen misslyckades");
                return new CdBurnResult(false, UiErrors.FromException(ex, "Kunde inte förbereda ljuden."));
            }

            // Build the raw Red Book image and write it (COM on a worker thread).
            IStream? image = null;
            try
            {
                var (img, sectorCount) = await Task.Run(
                    () => BuildRawAudioImage(trackPcm, null, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
                image = img;

                await Task.Run(
                    () => WriteRawAudioAsync(driveIndex, image, sectorCount, fileNames, onProgress, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return new CdBurnResult(false, "Avbrutet.");
            }
            catch (Exception ex)
            {
                Log.For(typeof(CdBurnService)).LogError(ex, "Brännningen misslyckades");
                return new CdBurnResult(false, UiErrors.FromException(ex, "Brännningen misslyckades."));
            }
            finally
            {
                if (image is not null)
                {
                    try { Marshal.ReleaseComObject(image); } catch { }
                }
            }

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

    // ── Red Book audio CD writer (#44) ────────────────────────────────────────
    // Decodes each source file to 44.1 kHz / 16-bit / stereo PCM with the app-managed
    // ffmpeg, pads each track to a whole CD frame (2352 bytes), assembles a raw DAO
    // image via IRawCDImageCreator, and writes it with IDiscFormat2RawCD. Per-track
    // progress (#48) is reported through onProgress.

    /// <summary>
    /// Decodes <paramref name="sourcePath"/> to a temp WAV (44.1 kHz, 16-bit, stereo,
    /// PCM) using the app-managed ffmpeg. Returns the WAV path; the caller deletes it.
    /// </summary>
    private async Task<string> DecodeToPcmWavAsync(
        string sourcePath,
        string ffmpegPath,
        CancellationToken cancellationToken)
    {
        var outPath = Path.Combine(Path.GetTempPath(), "videopiper-cd-" + Guid.NewGuid().ToString("N") + ".wav");
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            WorkingDirectory = SafeWorkingDirectory.Resolve(null),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(sourcePath);
        psi.ArgumentList.Add("-ar");
        psi.ArgumentList.Add("44100");
        psi.ArgumentList.Add("-ac");
        psi.ArgumentList.Add("2");
        psi.ArgumentList.Add("-c:a");
        psi.ArgumentList.Add("pcm_s16le");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("wav");
        psi.ArgumentList.Add(outPath);

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
            using var registration = cancellationToken.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            });
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (process.ExitCode != 0 || !File.Exists(outPath))
            {
                var err = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(err) ? "Kunde inte avkoda ljudet." : err.Trim());
            }

            return outPath;
        }
        finally
        {
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
        }
    }

    /// <summary>
    /// Reads a WAV file's PCM data (skipping the 44-byte canonical header) and returns
    /// it padded to a whole number of Red Book frames (2352 bytes each). Throws when the
    /// file is not 16-bit PCM or is empty.
    /// </summary>
    private static byte[] ReadPcmPaddedToFrame(string wavPath)
    {
        var bytes = File.ReadAllBytes(wavPath);
        if (bytes.Length < 44 ||
            bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F' ||
            bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E')
        {
            throw new InvalidOperationException("Ogiltig WAV-fil (forväntar RIFF/WAVE).");
        }

        // Confirm 16-bit PCM (audioFormat == 1) at offset 20.
        var audioFormat = BitConverter.ToUInt16(bytes, 20);
        if (audioFormat != 1)
        {
            throw new InvalidOperationException("WAV-filen är inte 16-bitars PCM.");
        }

        var pcm = new byte[bytes.Length - 44];
        Array.Copy(bytes, 44, pcm, 0, pcm.Length);
        if (pcm.Length == 0)
        {
            throw new InvalidOperationException("Ljudfilen är tom.");
        }

        // Pad to a whole number of frames.
        var frameSize = CdBurnHelpers.CdBytesPerFrame;
        var paddedLength = ((pcm.Length + frameSize - 1) / frameSize) * frameSize;
        if (paddedLength != pcm.Length)
        {
            var padded = new byte[paddedLength];
            Array.Copy(pcm, padded, pcm.Length);
            return padded;
        }

        return pcm;
    }

    /// <summary>
    /// Builds a raw Red Book DAO image from per-track PCM buffers via
    /// <see cref="MsftRawCDImageCreator"/>. Returns the assembled <see cref="IStream"/>
    /// (caller releases it) and the total sector count.
    /// </summary>
    private static (IStream Image, int SectorCount) BuildRawAudioImage(
        IReadOnlyList<byte[]> trackPcm,
        Action<int, string, double, string>? onTrack,
        CancellationToken cancellationToken)
    {
        var creator = new MsftRawCDImageCreator();
        creator.ResultingImageType = IMAPI_FORMAT2_RAW_CD_DATA_SECTOR_TYPE.IMAPI_FORMAT2_RAW_CD_SUBCODE_IS_COOKED;
        creator.DisableGaplessAudio = false;
        creator.StartingTrackNumber = 1;

        var totalSectors = 0;
        for (var i = 0; i < trackPcm.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pcm = trackPcm[i];
            var stream = CreateMemStream(pcm);
            creator.AddTrack(IMAPI_CD_SECTOR_TYPE.IMAPI_CD_SECTOR_AUDIO, stream);
            Marshal.ReleaseComObject(stream);
            totalSectors += pcm.Length / CdBurnHelpers.CdBytesPerFrame;
            onTrack?.Invoke(i, $"Spår {i + 1}", 0.0, "Förbereder…");
        }

        var image = creator.CreateResultImage();
        return (image, totalSectors);
    }

    /// <summary>Creates an in-memory <see cref="IStream"/> over <paramref name="data"/>.</summary>
    private static IStream CreateMemStream(byte[] data)
    {
        // Allocate an HGlobal, copy the data in, and create a COM IStream over it.
        var hGlobal = System.Runtime.InteropServices.Marshal.AllocHGlobal(data.Length);
        try
        {
            System.Runtime.InteropServices.Marshal.Copy(data, 0, hGlobal, data.Length);
            CreateStreamOnHGlobal(hGlobal, deleteOnRelease: true, out var stream);
            return stream;
        }
        catch
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(hGlobal);
            throw;
        }
    }

    [System.Runtime.InteropServices.DllImport("ole32.dll")]
    private static extern void CreateStreamOnHGlobal(IntPtr hGlobal, bool deleteOnRelease, out IStream ppStream);

    /// <summary>
    /// Writes a raw Red Book DAO image to the selected recorder via
    /// <see cref="MsftDiscFormat2RawCD"/>. Reports per-track progress through
    /// <paramref name="onProgress"/> (#48). Throws on failure (caller maps to Swedish).
    /// </summary>
    private static void WriteRawAudioAsync(
        int driveIndex,
        IStream image,
        int sectorCount,
        IReadOnlyList<string> fileNames,
        Action<CdBurnProgress> onProgress,
        CancellationToken cancellationToken)
    {
        var m = new MsftDiscMaster2();
        if (!m.IsSupportedEnvironment)
        {
            throw new InvalidOperationException("Brännning stöds inte på den här datorn (IMAPI2 saknas).");
        }

        string recorderId = m[driveIndex];
        var r = new MsftDiscRecorder2();
        r.InitializeDiscRecorder(recorderId);

        var fmt = new MsftDiscFormat2RawCD();
        fmt.Recorder = r;
        fmt.ClientName = "Video Piper";
        fmt.RequestedSectorType = IMAPI_FORMAT2_RAW_CD_DATA_SECTOR_TYPE.IMAPI_FORMAT2_RAW_CD_SUBCODE_IS_COOKED;

        if (!fmt.IsRecorderSupported(r))
        {
            throw new InvalidOperationException("Upptagaren stöder inte brännning av audio-CD.");
        }

        if (!fmt.IsCurrentMediaSupported(r))
        {
            throw new InvalidOperationException("Media i upptagaren stöds inte för brännning.");
        }

        if (!fmt.MediaPhysicallyBlank && !fmt.MediaHeuristicallyBlank)
        {
            throw new InvalidOperationException("Media i upptagaren är inte blank.");
        }

        // Per-track progress (#48): map the write event onto track boundaries.
        var total = fileNames.Count;
        var sectorsPerTrack = sectorCount / Math.Max(1, total);
        fmt.Update += (sender, args) =>
        {
            if (args is not IDiscFormat2RawCDEventArgs e)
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
                IMAPI_FORMAT2_RAW_CD_WRITE_ACTION.IMAPI_FORMAT2_RAW_CD_WRITE_ACTION_WRITING => "Skriver…",
                IMAPI_FORMAT2_RAW_CD_WRITE_ACTION.IMAPI_FORMAT2_RAW_CD_WRITE_ACTION_FINISHING => "Avslutar…",
                IMAPI_FORMAT2_RAW_CD_WRITE_ACTION.IMAPI_FORMAT2_RAW_CD_WRITE_ACTION_PREPARING => "Förbereder…",
                _ => "Bränner…",
            };

            if (percent >= 100.0)
            {
                action = "Klar";
            }

            // Current track = which track's sector range the write is in.
            var written = e.LastWrittenLba - e.StartLba;
            var trackIndex = sectorsPerTrack > 0 ? Math.Min(total - 1, written / sectorsPerTrack) : 0;
            var fileName = trackIndex >= 0 && trackIndex < fileNames.Count ? fileNames[trackIndex] : null;
            onProgress(new CdBurnProgress(percent, action, fileName, total, trackIndex));
        };

        cancellationToken.Register(() =>
        {
            try { fmt.CancelWrite(); } catch { }
        });

        fmt.PrepareMedia();
        try
        {
            fmt.WriteMedia(image);
        }
        finally
        {
            try { fmt.ReleaseMedia(); } catch { }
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
[TypeLibType(TypeLibTypeFlags.FNonExtensible | TypeLibTypeFlags.FOleAutomation | TypeLibTypeFlags.FDispatchable)]
[Guid("27354142-7F64-5B0F-8F00-5D77AFBE261E")]
internal interface DDiscFormat2RawCDEvents
{
    [DispId(0x200)]
    [MethodImpl(MethodImplOptions.InternalCall, MethodCodeType = MethodCodeType.Runtime)]
    void Update([In, MarshalAs(UnmanagedType.IDispatch)] object sender, [In, MarshalAs(UnmanagedType.IDispatch)] object progress);
}

[ComVisible(false)]
[ComEventInterface(typeof(DDiscFormat2RawCDEvents), typeof(DiscFormat2RawCD_EventProvider))]
[TypeLibType(TypeLibTypeFlags.FHidden)]
internal interface DiscFormat2RawCD_Event
{
    event DiscFormat2RawCD_EventHandler Update;
}

[ClassInterface(ClassInterfaceType.None)]
internal sealed class DiscFormat2RawCD_EventProvider : DiscFormat2RawCD_Event, IDisposable
{
    private Hashtable m_aEventSinkHelpers = new Hashtable();
    private IConnectionPoint m_connectionPoint = null!;

    public DiscFormat2RawCD_EventProvider(object pointContainer)
    {
        lock (this)
        {
            var eventsGuid = typeof(DDiscFormat2RawCDEvents).GUID;
            var connectionPointContainer = pointContainer as IConnectionPointContainer;
            if (connectionPointContainer is null)
            {
                throw new InvalidOperationException("Object är inte en IConnectionPointContainer.");
            }
            connectionPointContainer.FindConnectionPoint(ref eventsGuid, out m_connectionPoint);
        }
    }

    public event DiscFormat2RawCD_EventHandler Update
    {
        add
        {
            lock (this)
            {
                var helper = new DiscFormat2RawCD_SinkHelper(value);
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
                if (m_aEventSinkHelpers[value] is DiscFormat2RawCD_SinkHelper helper)
                {
                    m_connectionPoint.Unadvise(helper.Cookie);
                    m_aEventSinkHelpers.Remove(helper.UpdateDelegate);
                }
            }
        }
    }

    ~DiscFormat2RawCD_EventProvider() => Cleanup();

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
            foreach (DiscFormat2RawCD_SinkHelper helper in m_aEventSinkHelpers.Values)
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
internal sealed class DiscFormat2RawCD_SinkHelper : DDiscFormat2RawCDEvents
{
    private int m_dwCookie;
    private DiscFormat2RawCD_EventHandler m_UpdateDelegate;

    internal DiscFormat2RawCD_SinkHelper(DiscFormat2RawCD_EventHandler eventHandler)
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

    public DiscFormat2RawCD_EventHandler UpdateDelegate
    {
        get => m_UpdateDelegate;
        set => m_UpdateDelegate = value;
    }
}

[UnmanagedFunctionPointer(CallingConvention.StdCall)]
internal delegate void DiscFormat2RawCD_EventHandler([In, MarshalAs(UnmanagedType.IDispatch)] object sender, [In, MarshalAs(UnmanagedType.IDispatch)] object progress);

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
// ============================================================================
// Red Book (audio CD) raw-writing interop — IRawCDImageCreator + IDiscFormat2RawCD.
// GUIDs from the classic IMAPI2 Interop.cs (awalsh128/IMAPI2), verified against
// the Microsoft IMAPI2 type library.
// ============================================================================

/// <summary>Sector type written into a raw CD image (Red Book audio = 0).</summary>
internal enum IMAPI_CD_SECTOR_TYPE
{
    IMAPI_CD_SECTOR_AUDIO = 0,
    IMAPI_CD_SECTOR_MODE_ZERO = 1,
    IMAPI_CD_SECTOR_MODE1 = 2,
    IMAPI_CD_SECTOR_MODE2FORM0 = 3,
    IMAPI_CD_SECTOR_MODE2FORM1 = 4,
    IMAPI_CD_SECTOR_MODE2FORM2 = 5,
    IMAPI_CD_SECTOR_MODE1RAW = 6,
    IMAPI_CD_SECTOR_MODE2FORM0RAW = 7,
    IMAPI_CD_SECTOR_MODE2FORM1RAW = 8,
    IMAPI_CD_SECTOR_MODE2FORM2RAW = 9,
}

/// <summary>Subcode flavour for the raw image.</summary>
internal enum IMAPI_FORMAT2_RAW_CD_DATA_SECTOR_TYPE
{
    IMAPI_FORMAT2_RAW_CD_SUBCODE_PQ_ONLY = 1,
    IMAPI_FORMAT2_RAW_CD_SUBCODE_IS_COOKED = 2,
    IMAPI_FORMAT2_RAW_CD_SUBCODE_IS_RAW = 3,
}

/// <summary>Write phase reported by IDiscFormat2RawCD.</summary>
internal enum IMAPI_FORMAT2_RAW_CD_WRITE_ACTION
{
    IMAPI_FORMAT2_RAW_CD_WRITE_ACTION_UNKNOWN = 0,
    IMAPI_FORMAT2_RAW_CD_WRITE_ACTION_PREPARING = 1,
    IMAPI_FORMAT2_RAW_CD_WRITE_ACTION_WRITING = 2,
    IMAPI_FORMAT2_RAW_CD_WRITE_ACTION_FINISHING = 3,
}

[ComImport]
[Guid("25983550-9D65-49CE-B335-40630D901227")]
[TypeLibType(TypeLibTypeFlags.FDual | TypeLibTypeFlags.FDispatchable | TypeLibTypeFlags.FNonExtensible)]
internal interface IRawCDImageCreator
{
    [DispId(0x200)]
    IStream CreateResultImage();

    [DispId(0x201)]
    int AddTrack(IMAPI_CD_SECTOR_TYPE dataType, [In, MarshalAs(UnmanagedType.Interface)] IStream data);

    [DispId(0x202)]
    void AddSpecialPregap([In, MarshalAs(UnmanagedType.Interface)] IStream data);

    [DispId(0x203)]
    void AddSubcodeRWGenerator([In, MarshalAs(UnmanagedType.Interface)] IStream subcode);

    [DispId(0x100)]
    IMAPI_FORMAT2_RAW_CD_DATA_SECTOR_TYPE ResultingImageType { set; get; }

    [DispId(0x101)]
    int StartOfLeadout { get; }

    [DispId(0x102)]
    int StartOfLeadoutLimit { set; get; }

    [DispId(0x103)]
    bool DisableGaplessAudio { set; get; }

    [DispId(260)]
    string MediaCatalogNumber { set; get; }

    [DispId(0x105)]
    int StartingTrackNumber { set; get; }

    [DispId(0x107)]
    int NumberOfExistingTracks { get; }

    [DispId(0x108)]
    int LastUsedUserSectorInImage { get; }
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FDual | TypeLibTypeFlags.FDispatchable | TypeLibTypeFlags.FNonExtensible)]
[Guid("27354143-7F64-5B0F-8F00-5D77AFBE261E")]
internal interface IDiscFormat2RawCDEventArgs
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

    [DispId(0x301)]
    IMAPI_FORMAT2_RAW_CD_WRITE_ACTION CurrentAction { get; }

    [DispId(770)]
    int ElapsedTime { get; }

    [DispId(0x303)]
    int RemainingTime { get; }
}

[ComImport]
[TypeLibType(TypeLibTypeFlags.FDual | TypeLibTypeFlags.FDispatchable | TypeLibTypeFlags.FNonExtensible)]
[Guid("27354142-7F64-5B0F-8F00-5D77AFBE261E")]
internal interface IDiscFormat2RawCD
{
    [DispId(0x800)]
    bool IsRecorderSupported([In, MarshalAs(UnmanagedType.Interface)] IDiscRecorder2 Recorder);

    [DispId(0x801)]
    bool IsCurrentMediaSupported([In, MarshalAs(UnmanagedType.Interface)] IDiscRecorder2 Recorder);

    [DispId(0x700)]
    bool MediaPhysicallyBlank { get; }

    [DispId(0x701)]
    bool MediaHeuristicallyBlank { get; }

    [DispId(0x200)]
    void PrepareMedia();

    [DispId(0x201)]
    void WriteMedia([In, MarshalAs(UnmanagedType.Interface)] IStream data);

    [DispId(0x202)]
    void WriteMedia2([In, MarshalAs(UnmanagedType.Interface)] IStream data, int streamLeadInSectors);

    [DispId(0x203)]
    void CancelWrite();

    [DispId(0x204)]
    void ReleaseMedia();

    [DispId(0x205)]
    void SetWriteSpeed(int RequestedSectorsPerSecond, bool RotationTypeIsPureCAV);

    [DispId(0x100)]
    IDiscRecorder2 Recorder { set; get; }

    [DispId(0x102)]
    bool BufferUnderrunFreeDisabled { set; get; }

    [DispId(0x103)]
    int StartOfNextSession { get; }

    [DispId(260)]
    int LastPossibleStartOfLeadout { get; }

    [DispId(0x109)]
    IMAPI_FORMAT2_RAW_CD_DATA_SECTOR_TYPE RequestedSectorType { set; get; }

    [DispId(0x10a)]
    string ClientName { set; get; }
}

[ComImport]
[ComSourceInterfaces("DDiscFormat2RawCDEvents\0")]
[Guid("27354128-7F64-5B0F-8F00-5D77AFBE261E")]
[TypeLibType(TypeLibTypeFlags.FCanCreate)]
[ClassInterface(ClassInterfaceType.None)]
internal class MsftDiscFormat2RawCDClass
{
}

[ComImport]
[CoClass(typeof(MsftDiscFormat2RawCDClass))]
[Guid("27354155-8F64-5B0F-8F00-5D77AFBE261E")]
internal interface MsftDiscFormat2RawCD : IDiscFormat2RawCD, DiscFormat2RawCD_Event
{
}

[ComImport]
[Guid("25983561-9D65-49CE-B335-40630D901227")]
[TypeLibType(TypeLibTypeFlags.FCanCreate)]
[ClassInterface(ClassInterfaceType.None)]
internal class MsftRawCDImageCreatorClass
{
}

[ComImport]
[Guid("25983550-9D65-49CE-B335-40630D901227")]
[CoClass(typeof(MsftRawCDImageCreatorClass))]
internal interface MsftRawCDImageCreator : IRawCDImageCreator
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
    public CdBurnService()
    {
    }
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
