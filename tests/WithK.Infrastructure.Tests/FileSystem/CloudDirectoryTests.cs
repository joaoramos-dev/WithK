using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WithK.Application.Abstractions;
using WithK.Application.Pipeline.Discovery;
using WithK.Domain.Files;
using WithK.Domain.Fingerprinting;
using WithK.Infrastructure.FileSystem;
using WithK.Infrastructure.Fingerprinting;
using WithK.Infrastructure.Windows;
using WithK.TestKit;

namespace WithK.Infrastructure.Tests.FileSystem;

public class CloudDirectoryTests
{
    [Theory]
    [InlineData(0x9000001Au, true)] // CLOUD
    [InlineData(0x9000601Au, true)] // CLOUD_6
    [InlineData(0x9000F01Au, true)] // CLOUD_F
    [InlineData(0xA0000003u, false)] // junction ou ponto de montagem
    [InlineData(0xA000000Cu, false)] // symlink
    [InlineData(0x8000001Bu, false)] // AppExecLink
    [InlineData(0x9000001Cu, false)] // ProjFS
    [InlineData(0u, false)]
    public void Only_cloud_tags_are_entered(uint tag, bool expected) => Assert.Equal(expected, NativeFile.IsCloudTag(tag));

    [Fact]
    public void Junction_tag_is_read_without_following()
    {
        using var s = new SandboxBuilder();
        var real = s.Dir("real");
        Assert.Equal(0xA0000003u, NativeFile.ReadDirectoryReparseTag(s.Junction("j", real)));
        Assert.Equal(0u, NativeFile.ReadDirectoryReparseTag(real));
    }

    /// <summary>Provedor de nuvem mínimo (Cloud Files API), registrado só dentro da sandbox e removido no final.</summary>
    [Fact]
    public async Task Real_cloud_directory_is_listed_and_junction_beside_it_is_not()
    {
        using var outside = new SandboxBuilder();
        using var s = new SandboxBuilder();
        outside.File("fora.bin", 10);
        var root = s.Dir("nuvem");
        var sub = s.Dir(@"nuvem\sub");
        s.File(@"nuvem\sub\a.bin", 1234);
        s.Junction("j", outside.Root);

        using (new SyncRootRegistration(root))
        {
            SyncRootRegistration.Convert(sub);
            Assert.True(NativeFile.IsCloudTag(NativeFile.ReadDirectoryReparseTag(sub)!.Value));

            var snapshot = await new DiscoveryStage(new FileSystemScanner(), new FakeClock()).RunAsync(new ScanRequest([s.Root]));

            Assert.Contains(sub, snapshot.CloudDirectories, StringComparer.OrdinalIgnoreCase);
            Assert.Equal((1L, 1234L), (snapshot.FileCount, snapshot.TotalBytes));
            Assert.Equal(1, snapshot.LinksNotFollowed);
        }
    }

    /// <summary>Arquivo só na nuvem de verdade: precisa ser reconhecido, nunca lido e continuar desidratado.</summary>
    [Fact]
    public async Task Dehydrated_file_is_recognized_and_never_downloaded()
    {
        using var s = new SandboxBuilder();
        var root = s.Dir("nuvem");
        var cloud = s.File(@"nuvem\a.bin", 200_000);
        s.File("copia.bin", 200_000);

        using (new SyncRootRegistration(root))
        {
            SyncRootRegistration.Convert(cloud, dehydrate: true);
            var snapshot = await new DiscoveryStage(new FileSystemScanner(), new FakeClock()).RunAsync(new ScanRequest([s.Root]));
            Assert.Equal((1L, 200_000L), (snapshot.CloudPlaceholderCount, snapshot.CloudPlaceholderBytes));
            Assert.Empty(snapshot.SizeGroups);

            Assert.Equal(SkipReason.CloudPlaceholder, new FileIdentityReader().Read(cloud).Failure);
            var hash = await new ContentHasher().HashAsync(cloud, new FileIdentity(0, 0, 1, 200_000, default), HashMode.Full);
            Assert.Equal((SkipReason.CloudPlaceholder, 0L), (hash.Failure, hash.BytesRead));

            Assert.True(CloudPlaceholderPolicy.IsPlaceholder(File.GetAttributes(cloud)), "O arquivo foi baixado pela análise.");
        }
    }

    private sealed class SyncRootRegistration : IDisposable
    {
        private readonly string _path;

        public SyncRootRegistration(string path)
        {
            _path = path;
            var registration = new Registration
            {
                StructSize = (uint)Marshal.SizeOf<Registration>(),
                ProviderName = "WithK Testes",
                ProviderVersion = "1.0",
                ProviderId = new Guid("6b1f0c52-6b0e-4c39-9b52-3d6a4e1f7a10"),
            };
            var policies = new Policies { StructSize = (uint)Marshal.SizeOf<Policies>(), Hydration = 2, Population = 3 }; // FULL, ALWAYS_FULL
            Marshal.ThrowExceptionForHR(CfRegisterSyncRoot(path, ref registration, ref policies, 0));
        }

        public static void Convert(string path, bool dehydrate = false)
        {
            using var handle = CreateFile(path, 0x4000_0000 /* GENERIC_WRITE */, 7, IntPtr.Zero, 3, 0x0200_0000, IntPtr.Zero);
            Assert.False(handle.IsInvalid);
            Marshal.ThrowExceptionForHR(CfConvertToPlaceholder(handle, [1], 1, dehydrate ? 3u : 1u /* MARK_IN_SYNC, DEHYDRATE */, IntPtr.Zero, IntPtr.Zero));
        }

        public void Dispose() => Marshal.ThrowExceptionForHR(CfUnregisterSyncRoot(_path));

#pragma warning disable SYSLIB1054, CA5392 // DllImport simples, só nos testes: evita código unsafe neste projeto.
        [DllImport("cldapi.dll", CharSet = CharSet.Unicode)]
        private static extern int CfRegisterSyncRoot(string path, ref Registration registration, ref Policies policies, uint flags);

        [DllImport("cldapi.dll", CharSet = CharSet.Unicode)]
        private static extern int CfUnregisterSyncRoot(string path);

        [DllImport("cldapi.dll")]
        private static extern int CfConvertToPlaceholder(SafeFileHandle file, byte[] identity, uint length, uint flags, IntPtr usn, IntPtr overlapped);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
#pragma warning restore SYSLIB1054, CA5392

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Registration
        {
            public uint StructSize;
            public string ProviderName;
            public string ProviderVersion;
            public IntPtr SyncRootIdentity;
            public uint SyncRootIdentityLength;
            public IntPtr FileIdentity;
            public uint FileIdentityLength;
            public Guid ProviderId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Policies
        {
            public uint StructSize;
            public ushort Hydration;
            public ushort HydrationModifier;
            public ushort Population;
            public ushort PopulationModifier;
            public uint InSync;
            public uint HardLink;
            public uint PlaceholderManagement;
        }
    }
}
