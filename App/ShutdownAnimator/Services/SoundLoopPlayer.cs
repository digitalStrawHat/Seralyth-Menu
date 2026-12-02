using System.IO;
using NAudio.Vorbis;
using NAudio.Wave;

namespace ShutdownAnimator.Services;

public sealed class SoundLoopPlayer : IDisposable
{
    private IWavePlayer? _outputDevice;
    private WaveStream? _sourceStream;
    private WaveStream? _loopStream;

    public void Play(string path)
    {
        Stop();

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        _sourceStream = CreateStream(path);
        _loopStream = new LoopingWaveStream(_sourceStream);
        _outputDevice = new WaveOutEvent();
        _outputDevice.Init(_loopStream);
        _outputDevice.Play();
    }

    public void Stop()
    {
        _outputDevice?.Stop();
        _outputDevice?.Dispose();
        _outputDevice = null;

        _loopStream?.Dispose();
        _loopStream = null;

        _sourceStream?.Dispose();
        _sourceStream = null;
    }

    public void Dispose()
    {
        Stop();
    }

    private static WaveStream CreateStream(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        return extension == ".ogg"
            ? new VorbisWaveReader(path)
            : new AudioFileReader(path);
    }

    private sealed class LoopingWaveStream : WaveStream
    {
        private readonly WaveStream _sourceStream;

        public LoopingWaveStream(WaveStream sourceStream)
        {
            _sourceStream = sourceStream;
        }

        public override WaveFormat WaveFormat => _sourceStream.WaveFormat;

        public override long Length => _sourceStream.Length;

        public override long Position
        {
            get => _sourceStream.Position;
            set => _sourceStream.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int totalBytesRead = 0;

            while (totalBytesRead < count)
            {
                int bytesRead = _sourceStream.Read(buffer, offset + totalBytesRead, count - totalBytesRead);
                if (bytesRead == 0)
                {
                    if (_sourceStream.Position == 0)
                    {
                        break;
                    }

                    _sourceStream.Position = 0;
                }

                totalBytesRead += bytesRead;
            }

            return totalBytesRead;
        }
    }
}
