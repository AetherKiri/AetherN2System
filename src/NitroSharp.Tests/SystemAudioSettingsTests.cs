using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;
using Xunit;

namespace NitroSharp.Tests;

public sealed class SystemAudioSettingsTests
{
    [Theory]
    [InlineData(NsAudioKind.BackgroundMusic, false)]
    [InlineData(NsAudioKind.SoundEffect, true)]
    [InlineData(NsAudioKind.Voice, true)]
    public async Task MenuSuspendRequestsSetPolicyWithoutStartingPlayback(NsAudioKind kind, bool defaultPolicy)
    {
        await using var context = new AudioContext(new NitroSharp.Media.NullAudio.NullAudioDevice(AudioParameters.Default));
        using var audio = new AudioEntity("track", null, () => throw new InvalidOperationException(), context, kind);
        Assert.Equal(defaultPolicy, audio.SuspendForMenu);
        Assert.True(audio.Request(EnumConversions.ToEntityAction(BuiltInConstant.CompulsorySuspend)));
        Assert.True(audio.SuspendForMenu);
        audio.SetMenuSuspended(true);
        audio.SetMenuSuspended(false);
        Assert.True(audio.Request(EnumConversions.ToEntityAction(BuiltInConstant.EntrustSuspend)));
        Assert.Equal(defaultPolicy, audio.SuspendForMenu);
        Assert.False(audio.IsPlaying);
    }

    [Fact]
    public async Task RegisteredIdleMusicCanBeConfiguredAndSavedWithoutOpeningTheArchive()
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        await using var context = new AudioContext(new NitroSharp.Media.NullAudio.NullAudioDevice(AudioParameters.Default));
        using var audio = new AudioEntity("music", null,
            () => throw new InvalidOperationException("The decoder opened before playback."),
            context, NsAudioKind.BackgroundMusic) { SourcePath = "bgm/track.ogg" };
        audio.SetVolume(.5f, TimeSpan.Zero);
        audio.SetLooping(true);
        audio.WriteAudioSave(writer);
        Assert.False(audio.IsPlaying);
        Assert.Equal(TimeSpan.Zero, audio.Elapsed);
        Assert.True(bytes.Length > 0);
    }

    [Fact]
    public void ReplacingAnAudioRampUsesItsCurrentValueAndRestoresItsRemainingTime()
    {
        var pan = new AudioRamp(-1);
        pan.Start(1, TimeSpan.FromMilliseconds(1000), NsEaseFunction.Linear);
        pan.Advance(250);
        Assert.Equal(-.5f, pan.Value);
        pan.Start(.5f, TimeSpan.FromMilliseconds(200), NsEaseFunction.Linear);
        pan.Advance(50);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        pan.Write(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var restored = AudioRamp.Read(reader);
        Assert.Equal(-.25f, restored.Value);
        Assert.True(restored.Advance(150));
        Assert.Equal(.5f, restored.Value);
        Assert.False(restored.Advance(1));
    }

    [Fact]
    public void MissingSettingsDefaultToFullVolumeAndExplicitZeroRemainsMuted()
    {
        Assert.Equal(1, SystemAudioSettings.CalculateGain(null, null));
        Assert.Equal(0, SystemAudioSettings.CalculateGain(null, ConstantValue.Number(0)));
        Assert.Equal(0, SystemAudioSettings.CalculateGain(ConstantValue.Boolean(false), ConstantValue.Number(1000)));
        Assert.Equal(.35f, SystemAudioSettings.CalculateGain(ConstantValue.Boolean(true), ConstantValue.Number(350)));
    }

    [Fact]
    public void ScriptChannelFlagsAffectOnlyTheirOwnChannelAndCanUnmute()
    {
        using var globals = Globals("SYSTEM_sound_bgm", "SYSTEM_sound_volume_bgm",
            "SYSTEM_sound_se", "SYSTEM_sound_volume_se", "SYSTEM_sound_voice", "SYSTEM_sound_volume_voice");
        var vm = new NsScriptVM(new EmptyLocator(), globals);
        vm.GetFlag(0) = ConstantValue.Boolean(true);
        vm.GetFlag(1) = ConstantValue.Number(250);
        vm.GetFlag(2) = ConstantValue.Boolean(false);
        vm.GetFlag(3) = ConstantValue.Number(900);
        vm.GetFlag(4) = ConstantValue.Boolean(true);
        vm.GetFlag(5) = ConstantValue.Number(0);

        Assert.Equal(.25f, SystemAudioSettings.GetGain(vm, NsAudioKind.BackgroundMusic));
        Assert.Equal(0, SystemAudioSettings.GetGain(vm, NsAudioKind.SoundEffect));
        Assert.Equal(0, SystemAudioSettings.GetGain(vm, NsAudioKind.Voice));
        vm.GetFlag(2) = ConstantValue.Boolean(true);
        vm.GetFlag(5) = ConstantValue.Number(600);
        Assert.Equal(.9f, SystemAudioSettings.GetGain(vm, NsAudioKind.SoundEffect));
        Assert.Equal(.6f, SystemAudioSettings.GetGain(vm, NsAudioKind.Voice));
    }

    [Fact]
    public void CachedMissingNamesRefreshAfterGlobalsExpand()
    {
        using var globals = Globals();
        var vm = new NsScriptVM(new EmptyLocator(), globals);
        Assert.Equal(1, SystemAudioSettings.GetGain(vm, NsAudioKind.BackgroundMusic));
        GlobalsLookupTable expanded = vm.GlobalsLookup.WithGlobal("SYSTEM_sound_bgm", flag: true)
            .WithGlobal("SYSTEM_sound_volume_bgm", flag: true);
        typeof(NsScriptVM).GetMethod("UpdateGlobals", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(vm, new object[] { expanded });
        vm.GetFlag(0) = ConstantValue.Boolean(true);
        vm.GetFlag(1) = ConstantValue.Number(400);
        Assert.Equal(.4f, SystemAudioSettings.GetGain(vm, NsAudioKind.BackgroundMusic));
    }

    private static MemoryStream Globals(params string[] names)
    {
        using var heap = new MemoryStream();
        using var heapWriter = new BinaryWriter(heap, Encoding.UTF8, leaveOpen: true);
        var offsets = new int[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            offsets[i] = (int)heap.Position;
            byte[] bytes = Encoding.UTF8.GetBytes(names[i]);
            heapWriter.Write((ushort)bytes.Length);
            heapWriter.Write(bytes);
        }
        var result = new MemoryStream();
        using var writer = new BinaryWriter(result, Encoding.UTF8, leaveOpen: true);
        writer.Write((ushort)0); writer.Write((ushort)0);
        writer.Write((ushort)names.Length);
        foreach (int offset in offsets) writer.Write(offset);
        writer.Write((ushort)names.Length);
        for (ushort i = 0; i < names.Length; i++) writer.Write(i);
        writer.Write(heap.ToArray());
        result.Position = 0;
        return result;
    }

    private sealed class EmptyLocator : NsxModuleLocator
    {
        public override Stream OpenModule(string name) => throw new NotSupportedException();
        protected internal override SourceText LoadSourceText(string moduleName) => throw new NotSupportedException();
    }
}
