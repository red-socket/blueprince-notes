using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using BluePrinceNotes.Notes;
using UnityEngine;

namespace BluePrinceNotes.UI;

/// <summary>
/// Textures for the pictures in the open note, made at exactly the size they are shown at. Files are read and scaled
/// on worker threads; until a texture is ready, Get returns null.
/// </summary>
internal sealed class ImageTextures
{
    private sealed class Entry
    {
        public int Width, Height;
        public Task<byte[]> Task;
        public Texture2D Texture;
    }

    private readonly Dictionary<string, Entry> _entries = new();

    public Texture2D Get(string path, int width, int height)
    {
        if (!_entries.TryGetValue(path, out var e) || e.Width != width || e.Height != height)
        {
            if (e?.Texture != null) UnityEngine.Object.Destroy(e.Texture);
            e = new Entry { Width = width, Height = height };
            e.Task = Task.Run(() => Picture.FromPng(File.ReadAllBytes(path)).Shrink(width, height).ToTexture());
            _entries[path] = e;
        }
        if (e.Task != null && e.Task.IsCompleted)
        {
            var task = e.Task;
            e.Task = null;
            try { e.Texture = Upload(task.GetAwaiter().GetResult(), width, height); }
            catch (Exception ex) { Core.Log.Warning($"[Notepad] can't show {Path.GetFileName(path)}: {ex.Message}"); }
        }
        return e.Texture;
    }

    private static Texture2D Upload(byte[] px, int w, int h)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.LoadRawTextureData(px);
        tex.Apply(false, true);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.hideFlags = HideFlags.HideAndDontSave;  // the game unloads unused assets; keep ours
        return tex;
    }

    /// <summary>Frees everything (the note was closed).</summary>
    public void Clear()
    {
        foreach (var e in _entries.Values)
            if (e.Texture != null) UnityEngine.Object.Destroy(e.Texture);
        _entries.Clear();
    }
}
