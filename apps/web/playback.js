import { dialog, esc, fileOf } from "./ui.js";

export function connect(previous, target, available) {
  if (!previous) return [target];
  // Like the Unity router, change facing only at a matching pose boundary.
  // Each clip supplies its own directional atlas.
  const fits = (a, b) =>
    a.endPose === b.startPose &&
    (!a.allowedNext?.length || a.allowedNext.includes(b.actionId) || a === b);
  const queue = [[previous, []]],
    seen = new Set([previous]);
  for (let i = 0; i < queue.length; i++) {
    const [last, path] = queue[i];
    if (fits(last, target)) return [...path, target];
    for (const clip of available) {
      if (
        !seen.has(clip) &&
        fits(last, clip) &&
        clip.loopMode !== "loop"
      ) {
        seen.add(clip);
        queue.push([clip, [...path, clip]]);
      }
    }
  }
  throw new Error(
    "缺少 " +
      previous.actionId +
      " 到 " +
      target.actionId +
      " 的衔接动作或朝向",
  );
}
export async function preview(requested, available) {
  const metadata = await Promise.all(
    available.map(async (asset) => {
      const manifest = fileOf(asset, /^manifest\.json$/),
        atlas = fileOf(asset, /^atlas\.png$/);
      if (!manifest || !atlas) throw new Error("资产缺少动画清单或图集");
      const r = await fetch(manifest.url);
      if (!r.ok) throw new Error("无法读取动画清单");
      return { ...(await r.json()), asset, atlas };
    }),
  );
  let sequence = [];
  for (const a of requested) {
    const target = metadata.find((c) => c.asset.id === a.id);
    sequence.push(...connect(sequence.at(-1), target, metadata));
  }
  const images = new Map();
  await Promise.all(
    [...new Set(sequence)].map(async (c) => {
      const img = new Image();
      img.src = c.atlas.url;
      await img.decode();
      images.set(c, img);
    }),
  );
  const d = dialog(
    '<h2>动作预览</h2><div class="asset-stage player"><canvas aria-label="动画帧"></canvas></div><p id="clip-info"></p><input id="scrub" aria-label="选择帧" type="range" min="0" value="0"><div class="row"><button id="toggle">暂停</button><label>速度 <select id="speed"><option>.5</option><option selected>1</option><option>1.5</option><option>2</option></select></label><label class="check"><input type="checkbox" id="repeat">循环预览</label></div>',
  );
  const canvas = d.querySelector("canvas"),
    ctx = canvas.getContext("2d"),
    slider = d.querySelector("#scrub"),
    toggle = d.querySelector("#toggle"),
    repeat = d.querySelector("#repeat");
  let ci = 0,
    fi = 0,
    timer,
    playing = true,
    cycles = 0;
  repeat.checked = sequence.length === 1 && sequence[0].loopMode === "loop";
  function draw() {
    const c = sequence[ci];
    canvas.width = c.frameWidth;
    canvas.height = c.frameHeight;
    ctx.imageSmoothingEnabled = false;
    ctx.drawImage(
      images.get(c),
      (fi % c.columns) * c.frameWidth,
      Math.floor(fi / c.columns) * c.frameHeight,
      c.frameWidth,
      c.frameHeight,
      0,
      0,
      c.frameWidth,
      c.frameHeight,
    );
    d.querySelector("#clip-info").textContent =
      c.actionId +
      " · " +
      c.direction +
      "　" +
      (fi + 1) +
      " / " +
      c.frameCount +
      " 帧";
    slider.max = c.frameCount - 1;
    slider.value = fi;
    toggle.textContent = playing ? "暂停" : "播放";
  }
  function step() {
    clearTimeout(timer);
    draw();
    if (!playing) return;
    timer = setTimeout(
      () => {
        if (!canvas.isConnected || !d.open) return;
        const c = sequence[ci];
        if (fi + 1 < c.frameCount) {
          fi++;
        } else if (
          c.loopMode === "finite" &&
          ++cycles < Math.max(1, c.loopCount)
        ) {
          fi = 0;
        } else if (ci + 1 < sequence.length) {
          ci++;
          fi = 0;
          cycles = 0;
        } else if (repeat.checked) {
          ci = 0;
          fi = 0;
          cycles = 0;
        } else {
          playing = false;
          draw();
          return;
        }
        step();
      },
      sequence[ci].durationsMs[fi] / Number(d.querySelector("#speed").value),
    );
  }
  slider.oninput = () => {
    playing = false;
    fi = Number(slider.value);
    step();
  };
  toggle.onclick = () => {
    if (
      !playing &&
      ci === sequence.length - 1 &&
      fi === sequence[ci].frameCount - 1
    ) {
      ci = 0;
      fi = 0;
      cycles = 0;
    }
    playing = !playing;
    step();
  };
  d.querySelector("#speed").onchange = step;
  d.addEventListener("close", () => clearTimeout(timer), { once: true });
  step();
}
