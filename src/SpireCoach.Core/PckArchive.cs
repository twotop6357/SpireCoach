using System.Text;

namespace SpireCoach.Core;

/// <summary>Godot 4 PCK 파일을 읽기 전용으로 연다. 암호화된 팩은 지원하지 않는다.</summary>
public sealed class PckArchive : IDisposable
{
    private const uint Magic = 0x43504447; // "GDPC"

    private readonly FileStream _stream;

    // 팩 안 경로 → (파일 시작 위치(바이트), 크기(바이트), 플래그: 비트0=암호화)
    private readonly Dictionary<string, (long Offset, long Size, uint Flags)> _entries = new();

    /// <summary>팩의 목록(디렉터리)만 읽어 둔다.</summary>
    public PckArchive(string path)
    {
        _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new BinaryReader(_stream, Encoding.UTF8, leaveOpen: true);

        if (reader.ReadUInt32() != Magic) throw new InvalidDataException($"Not a Godot PCK file: {path}");
        uint format = reader.ReadUInt32();
        reader.ReadBytes(12); // 엔진 버전 major/minor/patch
        uint flags = reader.ReadUInt32();
        long fileBase = reader.ReadInt64();
        if ((flags & 1) != 0) throw new InvalidDataException("PCK directory is encrypted.");

        // 형식 3부터는 목록 위치가 헤더에 적혀 있고, 그 전에는 예약 영역(64바이트) 바로 뒤에 온다.
        if (format >= 3) _stream.Position = reader.ReadInt64();
        else reader.ReadBytes(64);

        uint count = reader.ReadUInt32();
        for (uint i = 0; i < count; i++)
        {
            var name = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32())).TrimEnd('\0');
            long offset = reader.ReadInt64();
            long size = reader.ReadInt64();
            reader.ReadBytes(16); // md5
            _entries[name] = (fileBase + offset, size, reader.ReadUInt32());
        }
    }

    /// <summary>팩 안에 들어 있는 모든 경로.</summary>
    public IEnumerable<string> Paths => _entries.Keys;

    /// <summary>팩 안의 텍스트 파일 하나를 UTF-8로 읽는다.</summary>
    public string ReadText(string innerPath)
    {
        if (!_entries.TryGetValue(innerPath, out var entry))
            throw new FileNotFoundException($"Not found in PCK: {innerPath}");
        if ((entry.Flags & 1) != 0) throw new InvalidDataException($"PCK entry is encrypted: {innerPath}");

        var buffer = new byte[entry.Size];
        _stream.Position = entry.Offset;
        _stream.ReadExactly(buffer);
        return new UTF8Encoding(false).GetString(buffer).TrimStart('﻿');
    }

    public void Dispose() => _stream.Dispose();
}
