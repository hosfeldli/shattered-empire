"""Generate the game's score candidates with ACE-Step 1.5 (fb/music, 2026-12-28).

Runs on the local GPU (ROCm/HIP on Windows for the AMD card; CUDA works too). DiT-only: the 5 Hz planning LM is
not loaded, the caption, BPM, key and duration in the plan are the whole brief. Every candidate is written as
<out>/<key>__<seed>.flac with a sidecar <key>__<seed>.json (prompt, seed, settings, seconds taken).

    python tools/music/acestep_generate.py --ace <ACE-Step checkout> --plan tools/music/score-plan.json \
        --out <dir> [--only key1,key2] [--candidates 3] [--model acestep-v15-sft] [--steps 50]

Run it at low priority (the project's low.ps1) and in batches: it uses the GPU, not the CPU, but loading is heavy.
tools/music/master-score.mjs then measures, ranks, loops and encodes the keepers.
"""
import argparse
import json
import os
import sys
import time
from pathlib import Path

ap = argparse.ArgumentParser()
ap.add_argument("--ace", required=True)
ap.add_argument("--plan", required=True)
ap.add_argument("--out", required=True)
ap.add_argument("--only", default="")
ap.add_argument("--candidates", type=int, default=3)
ap.add_argument("--model", default="acestep-v15-sft")
ap.add_argument("--steps", type=int, default=50)
ap.add_argument("--guidance", type=float, default=6.0)
args = ap.parse_args()

os.environ.setdefault("TORCH_COMPILE_BACKEND", "eager")
os.environ.setdefault("MIOPEN_FIND_MODE", "FAST")
os.environ.setdefault("TOKENIZERS_PARALLELISM", "false")
os.environ.setdefault("ACESTEP_LM_BACKEND", "pt")
sys.path.insert(0, args.ace)

from acestep.handler import AceStepHandler  # noqa: E402
from acestep.inference import GenerationParams, GenerationConfig, generate_music  # noqa: E402

plan = json.loads(Path(args.plan).read_text(encoding="utf-8"))
only = {k for k in args.only.split(",") if k}
out = Path(args.out)
out.mkdir(parents=True, exist_ok=True)

STYLE = plan["style"]
NEGATIVE = plan.get("avoid", "")

dit = AceStepHandler()
t0 = time.time()
status, ok = dit.initialize_service(project_root=args.ace, config_path=args.model, device="cuda")
print(f"init {ok} in {time.time() - t0:.1f}s: {status}", flush=True)
if not ok:
    sys.exit(1)

for track in plan["tracks"]:
    key = track["key"]
    if only and key not in only:
        continue
    seeds = track.get("seeds") or [1000 + 37 * i for i in range(args.candidates)]
    for seed in seeds[: args.candidates]:
        stem = f"{key}__{seed}"
        if (out / f"{stem}.flac").exists():
            continue
        caption = f"{track['caption']}, {STYLE}"
        params = GenerationParams(
            caption=caption,
            lyrics="[Instrumental]",
            instrumental=True,
            bpm=track.get("bpm"),
            keyscale=track.get("key_scale", ""),
            timesignature=str(track.get("time_signature", "4")),
            duration=float(track["seconds"]),
            inference_steps=args.steps,
            guidance_scale=args.guidance,
            seed=seed,
            thinking=False,
            use_cot_metas=False,
            use_cot_caption=False,
            use_cot_language=False,
            enable_normalization=False,
        )
        config = GenerationConfig(batch_size=1, use_random_seed=False, seeds=[seed], audio_format="flac")
        t1 = time.time()
        result = generate_music(dit, None, params, config, save_dir=str(out / "_raw"))
        took = time.time() - t1
        if not result.success or not result.audios:
            print(f"{stem}: FAILED {result.error}", flush=True)
            continue
        src = Path(result.audios[0]["path"])
        src.replace(out / f"{stem}.flac")
        meta = {"key": key, "seed": seed, "caption": caption, "bpm": track.get("bpm"), "key_scale": track.get("key_scale", ""),
                "seconds": track["seconds"], "model": args.model, "steps": args.steps, "guidance": args.guidance,
                "took_s": round(took, 1)}
        (out / f"{stem}.json").write_text(json.dumps(meta, indent=1), encoding="utf-8")
        print(f"{stem}: {took:.1f}s", flush=True)

print(f"all done in {time.time() - t0:.1f}s", flush=True)
