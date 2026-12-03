using System;
using UnityEngine;

namespace AnimalTwin
{
    [Serializable] public sealed class FrameSilhouette
    {
        // Top-left coordinates of the opaque silhouette inside its untrimmed frame.
        public int x, y, width, height;
    }

    [Serializable] public sealed class ClipDefinition
    {
        public int schemaVersion, version, frameCount, frameWidth, frameHeight, columns, rows, loopCount, pixelsPerUnit;
        public string petId, actionId, direction, loopMode, startPose, endPose, atlasSha256;
        public float pivotX, pivotY, distancePerCycle;
        public int[] durationsMs;
        public FrameSilhouette[] frames;
        public string[] allowedNext;
        [NonSerialized] public ClipLink Link;
        public string Key => actionId + "/" + direction;
        public float Seconds { get; private set; }

        public void Validate(string owner, ClipLink link)
        {
            if (schemaVersion != 1 || petId != owner || actionId != link.action || direction != link.direction ||
                version != link.version || string.IsNullOrEmpty(link.sheet_sha256) ||
                !string.Equals(atlasSha256, link.sheet_sha256, StringComparison.OrdinalIgnoreCase))
                throw ClientErrors.ForUser(new FormatException("动画与宠物身份或已发布版本不一致，请刷新宠物资源。"));
            if (frameCount < 1 || frameCount > 256 || columns < 1 || rows < 1 || rows > 256 || columns > 256 ||
                frameCount > columns * rows || frameWidth < 1 || frameHeight < 1 ||
                (long)columns * frameWidth > 8192 || (long)rows * frameHeight > 8192 ||
                (long)frameWidth * frameHeight * columns * rows > 16777216 ||
                durationsMs == null || durationsMs.Length != frameCount || pixelsPerUnit < 1 ||
                string.IsNullOrWhiteSpace(startPose) || string.IsNullOrWhiteSpace(endPose) ||
                !(pivotX >= 0 && pivotX <= 1 && pivotY >= 0 && pivotY <= 1 && distancePerCycle >= 0) ||
                Array.IndexOf(new[] { "once", "transition", "finite", "loop" }, loopMode) < 0)
                throw ClientErrors.ForUser(new FormatException("动画的图集布局或播放设置无效，请在工作室检查该动作的配置。"));
            Seconds = 0;
            foreach (int ms in durationsMs)
            {
                if (ms < 1 || ms > 60000) throw ClientErrors.ForUser(new FormatException("动画帧时长无效，每帧应为 1 至 60000 毫秒。"));
                Seconds += ms / 1000f;
            }
            Link = link;
        }

        public Rect FrameRect(int index) => new Rect(index % columns * frameWidth,
            (rows - 1 - index / columns) * frameHeight, frameWidth, frameHeight);
    }
}
