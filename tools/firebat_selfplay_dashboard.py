#!/usr/bin/env python3
import argparse
import json
import os
import re
import signal
import shutil
import subprocess
import sys
import threading
import time
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlparse


REPO_ROOT = Path(__file__).resolve().parents[1]
PROJECT = REPO_ROOT / "core-extensions" / "SabberStoneBasicAI" / "SabberStoneBasicAI.csproj"
DASH_ROOT = REPO_ROOT / "data" / "firebat-dashboard"
DEFAULT_ITERATION_ROOT = REPO_ROOT / "data" / "iterations"


def utc_now():
    return datetime.now(timezone.utc).isoformat(timespec="seconds")


def resolve_path(value, fallback):
    if value is None or str(value).strip() == "":
        return Path(fallback)
    path = Path(str(value)).expanduser()
    return path if path.is_absolute() else REPO_ROOT / path


def next_iteration(output_dir):
    output_dir.mkdir(parents=True, exist_ok=True)
    highest = 0
    for child in output_dir.iterdir():
        match = re.fullmatch(r"iter-(\d{3,})", child.name)
        if match:
            highest = max(highest, int(match.group(1)))
    return highest + 1


def as_int(data, key, fallback):
    try:
        return int(data.get(key, fallback))
    except (TypeError, ValueError):
        return fallback


def as_float(data, key, fallback):
    try:
        return float(data.get(key, fallback))
    except (TypeError, ValueError):
        return fallback


def read_tail(path, limit=70000):
    if not path or not Path(path).exists():
        return ""
    with open(path, "rb") as handle:
        handle.seek(0, os.SEEK_END)
        size = handle.tell()
        handle.seek(max(0, size - limit), os.SEEK_SET)
        return handle.read().decode("utf-8", errors="replace")


def file_info(path):
    path = Path(path)
    if not path.exists():
        return None
    stat = path.stat()
    return {
        "path": str(path),
        "bytes": stat.st_size,
        "modified": datetime.fromtimestamp(stat.st_mtime, timezone.utc).isoformat(timespec="seconds"),
    }


def pid_running(pid):
    try:
        os.kill(int(pid), 0)
        return True
    except (OSError, TypeError, ValueError):
        return False


def parse_key_values(line):
    result = {}
    for key, value in re.findall(r"([A-Za-z][A-Za-z0-9]*)=([^,\s]+)", line):
        if "/" in value:
            left, right = value.split("/", 1)
            if left.isdigit() and right.isdigit():
                result[key] = int(left)
                result[key + "Total"] = int(right)
                continue
        try:
            result[key] = int(value)
            continue
        except ValueError:
            pass
        try:
            result[key] = float(value)
            continue
        except ValueError:
            result[key] = value
    return result


def parse_log(text, running):
    metrics = {
        "phase": "running" if running else "idle",
        "progress": {},
        "training": [],
        "benchmarks": [],
    }
    for line in text.splitlines():
        if line.startswith("progress phase=selfplay"):
            metrics["phase"] = "self-play"
            metrics["progress"] = parse_key_values(line)
        elif line.startswith("Training policy/value model"):
            metrics["phase"] = "training"
        elif re.match(r"^(legal_value|full_info_value|legal_policy):", line):
            metrics["phase"] = "training"
            metrics["training"].append(line)
        elif line.startswith("Validation benchmark:"):
            metrics["phase"] = "validation"
            metrics["benchmarks"].append(line)
        elif "arena" in line.lower() or "wins (" in line:
            metrics["benchmarks"].append(line)
        elif line.startswith("No incumbent weights.") or line.startswith("Promoted ") or line.startswith("Kept incumbent"):
            metrics["phase"] = "complete"
            metrics["benchmarks"].append(line)
    if not running and metrics["phase"] in ("running", "self-play", "training", "validation"):
        metrics["phase"] = "complete"
    return metrics


def split_games(total, workers):
    workers = max(1, min(int(workers), int(total)))
    base = total // workers
    rem = total % workers
    counts = []
    start = 0
    for index in range(workers):
        count = base + (1 if index < rem else 0)
        counts.append((index, start, count))
        start += count
    return counts


def latest_progress_from_log(path):
    progress = {}
    for line in read_tail(path, 200000).splitlines():
        if line.startswith("progress phase=selfplay"):
            progress = parse_key_values(line)
    return progress


def merge_jsonl(shards, output_path):
    output_path.parent.mkdir(parents=True, exist_ok=True)
    with open(output_path, "w", encoding="utf-8") as out:
        for shard in shards:
            if not shard.exists():
                continue
            with open(shard, "r", encoding="utf-8") as inp:
                shutil.copyfileobj(inp, out)


def run_and_log(cmd, log, cwd=REPO_ROOT):
    log.write("$ " + " ".join(str(part) for part in cmd) + "\n")
    log.flush()
    process = subprocess.Popen(
        [str(part) for part in cmd],
        cwd=str(cwd),
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        text=True,
        bufsize=1,
    )
    lines = []
    for line in process.stdout:
        lines.append(line.rstrip("\n"))
        log.write(line)
        log.flush()
    return_code = process.wait()
    if return_code != 0:
        raise RuntimeError(f"command failed with exit code {return_code}: {' '.join(str(part) for part in cmd)}")
    return "\n".join(lines)


def parse_training_lines(lines):
    metrics = {"lines": lines}
    for line in lines:
        match = re.match(
            r"^(legal_value|full_info_value|legal_policy):([a-z_]+) train=(\d+) validation=(\d+) (.+)$",
            line,
        )
        if not match:
            continue
        kind, side, train_count, validation_count, rest = match.groups()
        entry = {
            "kind": kind,
            "side": side,
            "train": int(train_count),
            "validation": int(validation_count),
        }
        for key, value in re.findall(r"([a-zA-Z]+)=([0-9.]+)", rest):
            entry[key] = float(value)
        metrics.setdefault("entries", []).append(entry)

    entries = metrics.get("entries", [])
    def avg(kind, key):
        values = [entry[key] for entry in entries if entry.get("kind") == kind and key in entry]
        return sum(values) / len(values) if values else None

    metrics["legalPolicyValidationAcc"] = avg("legal_policy", "validationAcc")
    metrics["legalPolicyValidationNll"] = avg("legal_policy", "validationNll")
    metrics["legalValueValidationMse"] = avg("legal_value", "validationMse")
    metrics["fullInfoValueValidationMse"] = avg("full_info_value", "validationMse")
    return metrics


def parse_benchmark_report(text):
    scenarios = []
    current = None
    aggregate = None
    arena = None
    lines = [line.strip() for line in text.splitlines()]
    scenario_names = {
        "baseline mirror",
        "trained policy-value druid vs baseline zoo",
        "baseline druid vs trained policy-value zoo",
        "trained policy-value mirror",
        "candidate druid vs incumbent zoo",
        "incumbent druid vs candidate zoo",
        "candidate mirror",
        "incumbent mirror",
    }
    for line in lines:
        if line in scenario_names:
            current = {"name": line}
            scenarios.append(current)
            continue
        if current:
            p1 = re.match(r"^Firebat Combo Druid \((.*?)\): (\d+)/(\d+) wins \(([0-9.]+)%\)", line)
            if p1:
                current["player1Policy"] = p1.group(1)
                current["player1Wins"] = int(p1.group(2))
                current["games"] = int(p1.group(3))
                current["player1WinRate"] = float(p1.group(4)) / 100.0
                continue
            p2 = re.match(r"^Firebat Zoo Warlock \((.*?)\): (\d+)/(\d+) wins \(([0-9.]+)%\)", line)
            if p2:
                current["player2Policy"] = p2.group(1)
                current["player2Wins"] = int(p2.group(2))
                current["games"] = int(p2.group(3))
                current["player2WinRate"] = float(p2.group(4)) / 100.0
                continue
            details = re.match(r"^ties=(\d+), unfinished=(\d+), errors=(\d+), avgTurns=([0-9.]+), avgMoveMs=([0-9.]+), nodes=(\d+)", line)
            if details:
                current["ties"] = int(details.group(1))
                current["unfinished"] = int(details.group(2))
                current["errors"] = int(details.group(3))
                current["avgTurns"] = float(details.group(4))
                current["avgMoveMs"] = float(details.group(5))
                current["nodes"] = int(details.group(6))
                continue
        candidate = re.match(r"^Candidate vs baseline aggregate: (\d+)/(\d+) wins \(([0-9.]+)%\)", line)
        if candidate:
            aggregate = {
                "wins": int(candidate.group(1)),
                "games": int(candidate.group(2)),
                "winRate": float(candidate.group(3)) / 100.0,
            }
            continue
        arena_match = re.match(r"^Arena candidate aggregate: (\d+)/(\d+) wins \(([0-9.]+)%\), threshold=([0-9.]+)%, promote=(yes|no)", line)
        if arena_match:
            arena = {
                "wins": int(arena_match.group(1)),
                "games": int(arena_match.group(2)),
                "winRate": float(arena_match.group(3)) / 100.0,
                "threshold": float(arena_match.group(4)) / 100.0,
                "promoted": arena_match.group(5) == "yes",
            }

    return {
        "scenarios": scenarios,
        "candidateVsBaseline": aggregate,
        "candidateVsChampion": arena,
        "raw": text,
    }


def write_metrics(path, metrics):
    path.parent.mkdir(parents=True, exist_ok=True)
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(metrics, handle, indent=2)


def load_history(output_dir):
    output_dir = resolve_path(output_dir, DEFAULT_ITERATION_ROOT)
    rows = []
    for metrics_path in sorted(output_dir.glob("iter-*/metrics.json")):
        try:
            with open(metrics_path, "r", encoding="utf-8") as handle:
                row = json.load(handle)
        except (OSError, json.JSONDecodeError):
            continue
        row["metricsPath"] = str(metrics_path)
        rows.append(row)
    cumulative = 0
    for row in sorted(rows, key=lambda item: item.get("iteration", 0)):
        cumulative += int(row.get("selfPlay", {}).get("games", 0))
        row["cumulativeGames"] = cumulative
    return rows


def run_parallel_job(config_path):
    with open(config_path, "r", encoding="utf-8") as handle:
        config = json.load(handle)

    run_dir = Path(config["runDir"])
    iteration_dir = Path(config["iterationDir"])
    output_dir = Path(config["outputDir"])
    shard_dir = iteration_dir / "shards"
    log_path = Path(config["logPath"])
    selfplay_path = iteration_dir / "selfplay.jsonl"
    weights_path = iteration_dir / "weights.json"
    champion_path = Path(config["championPath"])
    run_dir.mkdir(parents=True, exist_ok=True)
    iteration_dir.mkdir(parents=True, exist_ok=True)
    shard_dir.mkdir(parents=True, exist_ok=True)

    with open(log_path, "a", buffering=1, encoding="utf-8") as log:
        log.write("Firebat Naxx parallel self-play iteration\n")
        log.write(f"iteration=iter-{int(config['iteration']):03d}, outputDir={iteration_dir}\n")
        log.write(f"champion={champion_path}\n")
        log.write(f"selfPlayPolicy={config['policy']}, games={config['games']}, seed={config['seed']}, workers={config['workers']}\n")
        log.write(
            f"depth={config['depth']}, width={config['width']}, timeMs={config['timeMs']}, "
            f"mctsSims={config['mctsSims']}, mctsCpuct={config['mctsCpuct']}\n"
        )
        if config.get("inputWeights"):
            log.write(f"inputWeights={config['inputWeights']}\n")

        shard_specs = split_games(int(config["games"]), int(config["workers"]))
        processes = []
        shard_paths = []
        started = time.time()
        for index, offset, count in shard_specs:
            shard_path = shard_dir / f"selfplay-shard-{index:02d}.jsonl"
            shard_log_path = shard_dir / f"worker-{index:02d}.log"
            shard_paths.append(shard_path)
            cmd = [
                "dotnet", "run",
                "--project", str(PROJECT),
                "-f", "net10.0",
                "--no-build",
                "--",
                "generate-selfplay-rollouts",
                "--games", str(count),
                "--seed", str(int(config["seed"]) + offset),
                "--output", str(shard_path),
                "--policy", str(config["policy"]),
                "--max-turns", str(config["maxTurns"]),
                "--max-decisions", str(config["maxDecisions"]),
                "--depth", str(config["depth"]),
                "--width", str(config["width"]),
                "--mcts-sims", str(config["mctsSims"]),
                "--mcts-cpuct", str(config["mctsCpuct"]),
                "--time-ms", str(config["timeMs"]),
                "--progress",
                "--progress-every", str(config.get("progressEvery", 10)),
            ]
            if config.get("inputWeights"):
                cmd.extend(["--weights", str(config["inputWeights"])])
            shard_log = open(shard_log_path, "w", buffering=1, encoding="utf-8")
            shard_log.write("$ " + " ".join(cmd) + "\n")
            process = subprocess.Popen(cmd, cwd=str(REPO_ROOT), stdout=shard_log, stderr=subprocess.STDOUT, text=True)
            processes.append({"index": index, "count": count, "path": shard_path, "logPath": shard_log_path, "log": shard_log, "process": process})

        last_reported_games = -1
        while True:
            aggregate = {
                "games": 0,
                "completed": 0,
                "unfinished": 0,
                "errors": 0,
                "decisionCapped": 0,
                "decisions": 0,
                "actions": 0,
                "policyRows": 0,
                "rows": 0,
                "nodes": 0,
                "avgMoveMsWeighted": 0.0,
            }
            running = False
            for worker in processes:
                if worker["process"].poll() is None:
                    running = True
                progress = latest_progress_from_log(worker["logPath"])
                if progress:
                    decisions = int(progress.get("decisions", 0))
                    aggregate["games"] += int(progress.get("games", 0))
                    aggregate["completed"] += int(progress.get("completed", 0))
                    aggregate["unfinished"] += int(progress.get("unfinished", 0))
                    aggregate["errors"] += int(progress.get("errors", 0))
                    aggregate["decisionCapped"] += int(progress.get("decisionCapped", 0))
                    aggregate["decisions"] += decisions
                    aggregate["actions"] += int(progress.get("actions", 0))
                    aggregate["policyRows"] += int(progress.get("policyRows", 0))
                    aggregate["rows"] += int(progress.get("rows", 0))
                    aggregate["nodes"] += int(progress.get("nodes", 0))
                    aggregate["avgMoveMsWeighted"] += float(progress.get("avgMoveMs", 0)) * decisions
            if aggregate["games"] != last_reported_games:
                avg = aggregate["avgMoveMsWeighted"] / aggregate["decisions"] if aggregate["decisions"] else 0
                elapsed = time.time() - started
                log.write(
                    f"progress phase=selfplay games={aggregate['games']}/{config['games']} workers={config['workers']} "
                    f"completed={aggregate['completed']} unfinished={aggregate['unfinished']} errors={aggregate['errors']} "
                    f"decisionCapped={aggregate['decisionCapped']} decisions={aggregate['decisions']} actions={aggregate['actions']} "
                    f"policyRows={aggregate['policyRows']} rows={aggregate['rows']} nodes={aggregate['nodes']} "
                    f"avgMoveMs={avg:0.1f} elapsedSec={elapsed:0.1f}\n"
                )
                last_reported_games = aggregate["games"]
            if not running:
                break
            time.sleep(2)

        for worker in processes:
            worker["log"].close()
            rc = worker["process"].wait()
            if rc != 0:
                raise RuntimeError(f"worker {worker['index']} failed with exit code {rc}; see {worker['logPath']}")

        elapsed = time.time() - started
        log.write(f"mergingShards={len(shard_paths)} output={selfplay_path}\n")
        merge_jsonl(shard_paths, selfplay_path)
        if not config.get("keepShards"):
            for shard_path in shard_paths:
                try:
                    shard_path.unlink()
                except OSError:
                    pass

        trainer_cmd = [
            sys.executable,
            str(REPO_ROOT / "tools" / "train_firebat_value.py"),
            str(selfplay_path),
            "--output", str(weights_path),
            "--epochs", str(config["epochs"]),
            "--policy-epochs", str(config["policyEpochs"]),
            "--learning-rate", str(config["learningRate"]),
            "--policy-learning-rate", str(config["policyLearningRate"]),
            "--l2", str(config["l2"]),
            "--holdout-mod", str(config["holdoutMod"]),
            "--seed", str(config["trainSeed"]),
        ]
        log.write("\nTraining policy/value model\n")
        training_text = run_and_log(trainer_cmd, log)
        training_lines = [line for line in training_text.splitlines() if re.match(r"^(legal_value|full_info_value|legal_policy):", line)]

        validation_cmd = [
            "dotnet", "run",
            "--project", str(PROJECT),
            "-f", "net10.0",
            "--no-build",
            "--",
            "pv-benchmark",
            "--weights", str(weights_path),
            "--games", str(config["benchmarkGames"]),
            "--seed", str(config["validationSeed"]),
            "--max-turns", str(config["maxTurns"]),
            "--depth", str(config["depth"]),
            "--width", str(config["width"]),
            "--mcts-sims", str(config["mctsSims"]),
            "--mcts-cpuct", str(config["mctsCpuct"]),
            "--time-ms", str(config["timeMs"]),
        ]
        log.write("\nValidation benchmark\n")
        validation_text = run_and_log(validation_cmd, log)

        arena_text = ""
        promoted = False
        if config.get("inputWeights"):
            arena_cmd = [
                "dotnet", "run",
                "--project", str(PROJECT),
                "-f", "net10.0",
                "--no-build",
                "--",
                "pv-arena",
                "--candidate", str(weights_path),
                "--incumbent", str(config["inputWeights"]),
                "--games", str(config["arenaGames"]),
                "--seed", str(config["arenaSeed"]),
                "--promotion-threshold", str(config["promotionThreshold"]),
                "--max-turns", str(config["maxTurns"]),
                "--depth", str(config["depth"]),
                "--width", str(config["width"]),
                "--mcts-sims", str(config["mctsSims"]),
                "--mcts-cpuct", str(config["mctsCpuct"]),
                "--time-ms", str(config["timeMs"]),
            ]
            log.write("\nArena gate\n")
            arena_text = run_and_log(arena_cmd, log)
            arena_report = parse_benchmark_report(arena_text)
            promoted = bool((arena_report.get("candidateVsChampion") or {}).get("promoted"))
            shutil.copyfile(weights_path if promoted else Path(config["inputWeights"]), champion_path)
            log.write(f"{'Promoted candidate' if promoted else 'Kept incumbent'} champion: {champion_path}\n")
        else:
            shutil.copyfile(weights_path, champion_path)
            promoted = True
            log.write(f"No incumbent weights. Promoted {weights_path} to champion.\n")

        validation_report = parse_benchmark_report(validation_text)
        arena_report = parse_benchmark_report(arena_text) if arena_text else None
        selfplay_info = latest_progress_from_log(log_path)
        metrics = {
            "schema": "firebat_naxx_iteration_metrics_v1",
            "createdAt": utc_now(),
            "iteration": int(config["iteration"]),
            "iterationName": f"iter-{int(config['iteration']):03d}",
            "weightsPath": str(weights_path),
            "championPath": str(champion_path),
            "inputWeightsPath": config.get("inputWeights"),
            "selfPlay": {
                "games": int(config["games"]),
                "workers": int(config["workers"]),
                "policy": config["policy"],
                "seed": int(config["seed"]),
                "completed": int(selfplay_info.get("completed", 0)),
                "unfinished": int(selfplay_info.get("unfinished", 0)),
                "errors": int(selfplay_info.get("errors", 0)),
                "decisionCapped": int(selfplay_info.get("decisionCapped", 0)),
                "decisions": int(selfplay_info.get("decisions", 0)),
                "actions": int(selfplay_info.get("actions", 0)),
                "policyRows": int(selfplay_info.get("policyRows", 0)),
                "rows": int(selfplay_info.get("rows", 0)),
                "nodes": int(selfplay_info.get("nodes", 0)),
                "avgMoveMs": float(selfplay_info.get("avgMoveMs", 0)),
                "elapsedSec": float(selfplay_info.get("elapsedSec", elapsed)),
                "gamesPerSec": int(config["games"]) / max(1.0, float(selfplay_info.get("elapsedSec", elapsed))),
            },
            "training": parse_training_lines(training_lines),
            "validation": validation_report,
            "arena": arena_report,
            "promoted": promoted,
        }
        write_metrics(iteration_dir / "metrics.json", metrics)
        log.write(f"metrics={iteration_dir / 'metrics.json'}\n")


class DashboardState:
    def __init__(self):
        self.lock = threading.Lock()
        self.process = None
        self.log_handle = None
        self.run = self._load_active()

    def is_running_locked(self):
        if self.process is not None:
            return self.process.poll() is None
        return bool(self.run and self.run.get("pid") and pid_running(self.run.get("pid")))

    def _load_active(self):
        path = DASH_ROOT / "active.json"
        if not path.exists():
            return None
        try:
            with open(path, "r", encoding="utf-8") as handle:
                return json.load(handle)
        except (OSError, json.JSONDecodeError):
            return None

    def start(self, params):
        with self.lock:
            if self.is_running_locked():
                raise RuntimeError("self-play is already running")

            output_dir = resolve_path(params.get("outputDir"), DEFAULT_ITERATION_ROOT)
            iteration = as_int(params, "iteration", next_iteration(output_dir))
            seed = as_int(params, "seed", int(time.time()) % 1000000)
            games = as_int(params, "games", 25)
            workers = max(1, as_int(params, "workers", 1))
            policy = str(params.get("policy", "mcts") or "mcts")
            run_id = f"{datetime.now().strftime('%Y%m%d-%H%M%S')}-iter-{iteration:03d}"
            run_dir = DASH_ROOT / "runs" / run_id
            run_dir.mkdir(parents=True, exist_ok=True)
            log_path = run_dir / "self-play.log"
            validation_seed = as_int(params, "validationSeed", seed + 100000)

            champion_path = output_dir / "champion.json"
            input_weights = str(params.get("weights") or "").strip()
            if not input_weights and champion_path.exists():
                input_weights = str(champion_path)
            elif not input_weights and iteration > 1:
                previous_weights = output_dir / f"iter-{iteration - 1:03d}" / "weights.json"
                if previous_weights.exists():
                    input_weights = str(previous_weights)
            if policy.startswith("trained") and not input_weights:
                policy = "mcts"

            job_config = {
                "runId": run_id,
                "runDir": str(run_dir),
                "logPath": str(log_path),
                "outputDir": str(output_dir),
                "iteration": iteration,
                "iterationDir": str(output_dir / f"iter-{iteration:03d}"),
                "championPath": str(champion_path),
                "inputWeights": input_weights or None,
                "policy": policy,
                "games": games,
                "workers": workers,
                "seed": seed,
                "validationSeed": validation_seed,
                "arenaSeed": as_int(params, "arenaSeed", validation_seed + 500000),
                "benchmarkGames": as_int(params, "benchmarkGames", 4),
                "arenaGames": as_int(params, "arenaGames", as_int(params, "benchmarkGames", 4)),
                "promotionThreshold": as_float(params, "promotionThreshold", 0.55),
                "epochs": as_int(params, "epochs", 6),
                "policyEpochs": as_int(params, "policyEpochs", as_int(params, "epochs", 6)),
                "learningRate": as_float(params, "learningRate", 0.03),
                "policyLearningRate": as_float(params, "policyLearningRate", as_float(params, "learningRate", 0.03)),
                "l2": as_float(params, "l2", 0.0001),
                "holdoutMod": as_int(params, "holdoutMod", 5),
                "trainSeed": as_int(params, "trainSeed", 1),
                "maxTurns": as_int(params, "maxTurns", 80),
                "maxDecisions": as_int(params, "maxDecisions", 1000),
                "depth": as_int(params, "depth", 4),
                "width": as_int(params, "width", 32),
                "mctsSims": as_int(params, "mctsSims", 80),
                "mctsCpuct": as_float(params, "mctsCpuct", 1.5),
                "timeMs": as_int(params, "timeMs", 1000),
                "progressEvery": as_int(params, "progressEvery", 10),
            }
            job_path = run_dir / "job.json"
            with open(job_path, "w", encoding="utf-8") as handle:
                json.dump(job_config, handle, indent=2)

            cmd = [sys.executable, str(Path(__file__).resolve()), "--run-job", str(job_path)]

            self.log_handle = open(log_path, "w", buffering=1, encoding="utf-8")
            self.process = subprocess.Popen(
                cmd,
                cwd=str(REPO_ROOT),
                stdout=self.log_handle,
                stderr=subprocess.STDOUT,
                text=True,
            )
            self.run = {
                "id": run_id,
                "pid": self.process.pid,
                "startedAt": utc_now(),
                "finishedAt": None,
                "returnCode": None,
                "command": cmd,
                "logPath": str(log_path),
                "runDir": str(run_dir),
                "outputDir": str(output_dir),
                "iteration": iteration,
                "iterationDir": str(output_dir / f"iter-{iteration:03d}"),
                "championPath": str(output_dir / "champion.json"),
                "games": games,
                "workers": workers,
                "policy": policy,
            }
            self._write_active_locked()
            threading.Thread(target=self._watch, daemon=True).start()
            return self.run

    def stop(self):
        with self.lock:
            if not self.is_running_locked():
                return False
            if self.process is not None:
                self.process.terminate()
            elif self.run and self.run.get("pid"):
                os.kill(int(self.run["pid"]), signal.SIGTERM)
            return True

    def _watch(self):
        process = self.process
        return_code = process.wait()
        with self.lock:
            if self.run is not None and self.process is process:
                self.run["returnCode"] = return_code
                self.run["finishedAt"] = utc_now()
                self._write_active_locked()
            if self.log_handle is not None:
                self.log_handle.close()
                self.log_handle = None

    def _write_active_locked(self):
        DASH_ROOT.mkdir(parents=True, exist_ok=True)
        with open(DASH_ROOT / "active.json", "w", encoding="utf-8") as handle:
            json.dump(self.run, handle, indent=2)

    def status(self):
        with self.lock:
            running = self.is_running_locked()
            run = dict(self.run) if self.run else None
        log = read_tail(run.get("logPath")) if run else ""
        metrics = parse_log(log, running)
        files = {}
        if run:
            iteration_dir = Path(run["iterationDir"])
            files = {
                "selfplay": file_info(iteration_dir / "selfplay.jsonl"),
                "weights": file_info(iteration_dir / "weights.json"),
                "metrics": file_info(iteration_dir / "metrics.json"),
                "champion": file_info(run["championPath"]),
                "log": file_info(run["logPath"]),
            }
        history_dir = run.get("outputDir") if run else DEFAULT_ITERATION_ROOT
        return {
            "running": running,
            "run": run,
            "metrics": metrics,
            "files": files,
            "history": load_history(history_dir),
            "logTail": log.splitlines()[-220:],
            "defaults": default_start_params(),
        }


STATE = DashboardState()


def default_start_params():
    return {
        "outputDir": str(DEFAULT_ITERATION_ROOT.relative_to(REPO_ROOT)),
        "iteration": next_iteration(DEFAULT_ITERATION_ROOT),
        "policy": "mcts",
        "games": 1000,
        "workers": 8,
        "seed": int(time.time()) % 1000000,
        "mctsSims": 80,
        "mctsCpuct": 1.5,
        "depth": 4,
        "width": 32,
        "timeMs": 1000,
        "epochs": 8,
        "policyEpochs": 8,
        "benchmarkGames": 100,
        "arenaGames": 100,
        "maxTurns": 80,
        "maxDecisions": 1000,
    }


HTML = r"""<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>Firebat Self-Play</title>
  <style>
    :root {
      color-scheme: light;
      --bg: #f5f7f9;
      --panel: #ffffff;
      --line: #d8e0e7;
      --text: #15202b;
      --muted: #607080;
      --accent: #1f7a6d;
      --accent-2: #b6423c;
      --ink: #0c1116;
    }
    * { box-sizing: border-box; }
    body {
      margin: 0;
      background: var(--bg);
      color: var(--text);
      font-family: Inter, ui-sans-serif, system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif;
      letter-spacing: 0;
    }
    header {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 24px;
      padding: 18px 28px;
      background: #ffffff;
      border-bottom: 1px solid var(--line);
    }
    h1 { margin: 0; font-size: 20px; font-weight: 700; }
    .status-pill {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      min-height: 34px;
      padding: 0 12px;
      border: 1px solid var(--line);
      background: #f9fbfc;
      font-size: 13px;
      font-weight: 650;
    }
    .dot { width: 9px; height: 9px; border-radius: 50%; background: #8a97a3; }
    .running .dot { background: var(--accent); }
    main {
      display: grid;
      grid-template-columns: minmax(280px, 380px) minmax(0, 1fr);
      gap: 18px;
      padding: 18px 28px 28px;
    }
    section {
      background: var(--panel);
      border: 1px solid var(--line);
      border-radius: 8px;
    }
    .wide-section { grid-column: 1 / -1; }
    .panel-head {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 12px;
      padding: 14px 16px;
      border-bottom: 1px solid var(--line);
    }
    h2 { margin: 0; font-size: 14px; font-weight: 750; }
    .form { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; padding: 16px; }
    label { display: grid; gap: 5px; font-size: 12px; color: var(--muted); }
    input, select {
      width: 100%;
      min-height: 34px;
      border: 1px solid #c7d1da;
      border-radius: 6px;
      padding: 7px 9px;
      background: #ffffff;
      color: var(--text);
      font: inherit;
      font-size: 13px;
    }
    .wide { grid-column: 1 / -1; }
    .actions {
      display: flex;
      gap: 10px;
      padding: 0 16px 16px;
    }
    button {
      min-height: 36px;
      border: 1px solid transparent;
      border-radius: 6px;
      padding: 0 14px;
      font: inherit;
      font-size: 13px;
      font-weight: 750;
      cursor: pointer;
    }
    button.primary { background: var(--accent); color: #ffffff; }
    button.secondary { background: #ffffff; color: var(--accent-2); border-color: #d9aaa6; }
    button:disabled { opacity: .55; cursor: default; }
    .grid {
      display: grid;
      grid-template-columns: repeat(4, minmax(120px, 1fr));
      gap: 12px;
      padding: 16px;
    }
    .metric {
      min-height: 82px;
      border: 1px solid var(--line);
      border-radius: 8px;
      padding: 12px;
      background: #fbfcfd;
    }
    .metric .label { color: var(--muted); font-size: 12px; }
    .metric .value { margin-top: 6px; color: var(--ink); font-size: 24px; font-weight: 800; }
    .progress-wrap { padding: 0 16px 16px; }
    .bar {
      height: 14px;
      overflow: hidden;
      border-radius: 7px;
      background: #e7edf2;
      border: 1px solid #d3dde5;
    }
    .bar > div { height: 100%; width: 0%; background: var(--accent); transition: width .25s ease; }
    .details {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 0;
      border-top: 1px solid var(--line);
    }
    .details pre, .files {
      margin: 0;
      min-height: 260px;
      max-height: 460px;
      overflow: auto;
      padding: 14px 16px;
      background: #0f1720;
      color: #d8e5ed;
      font: 12px ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
      line-height: 1.45;
      white-space: pre-wrap;
      overflow-wrap: anywhere;
    }
    .files {
      background: #fbfcfd;
      color: var(--text);
      border-right: 1px solid var(--line);
    }
    .file-row { padding: 8px 0; border-bottom: 1px solid var(--line); }
    .file-row strong { display: block; font-size: 12px; }
    .file-row span { display: block; color: var(--muted); font-size: 12px; overflow-wrap: anywhere; }
    .charts {
      display: grid;
      grid-template-columns: repeat(2, minmax(280px, 1fr));
      gap: 14px;
      padding: 16px;
    }
    .chart {
      min-height: 260px;
      border: 1px solid var(--line);
      border-radius: 8px;
      background: #fbfcfd;
      padding: 12px;
    }
    .chart h3 { margin: 0 0 8px; font-size: 13px; }
    canvas { display: block; width: 100%; height: 210px; }
    .legend { display: flex; flex-wrap: wrap; gap: 8px 12px; font-size: 12px; color: var(--muted); }
    .legend span::before {
      content: "";
      display: inline-block;
      width: 10px;
      height: 10px;
      margin-right: 5px;
      border-radius: 2px;
      background: var(--legend-color);
    }
    @media (max-width: 900px) {
      main { grid-template-columns: 1fr; padding: 14px; }
      header { padding: 16px 14px; }
      .grid { grid-template-columns: repeat(2, minmax(120px, 1fr)); }
      .details { grid-template-columns: 1fr; }
      .files { border-right: 0; border-bottom: 1px solid var(--line); }
      .charts { grid-template-columns: 1fr; }
    }
  </style>
</head>
<body>
  <header>
    <h1>Firebat Self-Play</h1>
    <div id="statusPill" class="status-pill"><span class="dot"></span><span id="statusText">Idle</span></div>
  </header>
  <main>
    <section>
      <div class="panel-head"><h2>Run</h2></div>
      <div class="form">
        <label class="wide">Output dir<input id="outputDir"></label>
        <label>Iteration<input id="iteration" type="number" min="1"></label>
        <label>Policy<select id="policy"><option value="mcts">mcts</option><option value="trained-pv">trained-pv</option><option value="random">random</option><option value="baseline">baseline</option></select></label>
        <label>Games<input id="games" type="number" min="1"></label>
        <label>Workers<input id="workers" type="number" min="1" max="16"></label>
        <label>Seed<input id="seed" type="number"></label>
        <label>MCTS sims<input id="mctsSims" type="number" min="1"></label>
        <label>cPuct<input id="mctsCpuct" type="number" min="0" step="0.1"></label>
        <label>Depth<input id="depth" type="number" min="1"></label>
        <label>Width<input id="width" type="number" min="1"></label>
        <label>Time ms<input id="timeMs" type="number" min="50"></label>
        <label>Epochs<input id="epochs" type="number" min="1"></label>
        <label>Policy epochs<input id="policyEpochs" type="number" min="1"></label>
        <label>Benchmark games<input id="benchmarkGames" type="number" min="0"></label>
        <label>Arena games<input id="arenaGames" type="number" min="0"></label>
      </div>
      <div class="actions">
        <button id="startBtn" class="primary">Start</button>
        <button id="stopBtn" class="secondary">Stop</button>
      </div>
    </section>
    <section>
      <div class="panel-head">
        <h2>Progress</h2>
        <span id="runId" class="status-pill">No run</span>
      </div>
      <div class="grid">
        <div class="metric"><div class="label">Games</div><div id="gamesMetric" class="value">0/0</div></div>
        <div class="metric"><div class="label">Policy Rows</div><div id="policyRowsMetric" class="value">0</div></div>
        <div class="metric"><div class="label">Avg Move Ms</div><div id="avgMoveMetric" class="value">0.0</div></div>
        <div class="metric"><div class="label">Nodes</div><div id="nodesMetric" class="value">0</div></div>
      </div>
      <div class="progress-wrap"><div class="bar"><div id="barFill"></div></div></div>
      <div class="details">
        <div id="files" class="files"></div>
        <pre id="log"></pre>
      </div>
    </section>
    <section class="wide-section">
      <div class="panel-head"><h2>Charts</h2><span id="historyCount" class="status-pill">0 checkpoints</span></div>
      <div class="charts">
        <div class="chart"><h3>Strength</h3><canvas id="strengthChart"></canvas><div id="strengthLegend" class="legend"></div></div>
        <div class="chart"><h3>Side Win Rates</h3><canvas id="sideChart"></canvas><div id="sideLegend" class="legend"></div></div>
        <div class="chart"><h3>Training</h3><canvas id="trainingChart"></canvas><div id="trainingLegend" class="legend"></div></div>
        <div class="chart"><h3>Throughput</h3><canvas id="throughputChart"></canvas><div id="throughputLegend" class="legend"></div></div>
      </div>
    </section>
  </main>
  <script>
    const fields = ["outputDir","iteration","policy","games","workers","seed","mctsSims","mctsCpuct","depth","width","timeMs","epochs","policyEpochs","benchmarkGames","arenaGames"];
    function value(id) {
      const el = document.getElementById(id);
      if (el.type === "number") return Number(el.value);
      return el.value;
    }
    function setDefaults(defaults) {
      for (const id of fields) {
        const el = document.getElementById(id);
        if (el && !el.dataset.touched && defaults[id] !== undefined) el.value = defaults[id];
      }
    }
    for (const id of fields) {
      const el = document.getElementById(id);
      el.addEventListener("input", () => { el.dataset.touched = "1"; });
    }
    async function startRun() {
      const body = {};
      for (const id of fields) body[id] = value(id);
      const res = await fetch("/api/start", {method: "POST", headers: {"Content-Type": "application/json"}, body: JSON.stringify(body)});
      if (!res.ok) alert(await res.text());
      await refresh();
    }
    async function stopRun() {
      await fetch("/api/stop", {method: "POST"});
      await refresh();
    }
    function formatBytes(bytes) {
      if (bytes === undefined || bytes === null) return "";
      if (bytes < 1024) return `${bytes} B`;
      if (bytes < 1048576) return `${(bytes / 1024).toFixed(1)} KB`;
      return `${(bytes / 1048576).toFixed(1)} MB`;
    }
    function renderFiles(files) {
      const root = document.getElementById("files");
      const names = [["selfplay","selfplay.jsonl"],["weights","weights.json"],["metrics","metrics.json"],["champion","champion.json"],["log","self-play.log"]];
      root.innerHTML = names.map(([key, label]) => {
        const info = files && files[key];
        if (!info) return `<div class="file-row"><strong>${label}</strong><span>pending</span></div>`;
        return `<div class="file-row"><strong>${label}</strong><span>${formatBytes(info.bytes)} · ${info.modified}</span><span>${info.path}</span></div>`;
      }).join("");
    }
    const colors = ["#1f7a6d", "#b6423c", "#3f6fb5", "#9b6b20", "#6b5fb5", "#4d7d2a"];
    function scenario(row, name) {
      return (((row || {}).validation || {}).scenarios || []).find(s => s.name === name)
        || (((row || {}).arena || {}).scenarios || []).find(s => s.name === name);
    }
    function rate(value) {
      return value === undefined || value === null ? null : Number(value) * 100;
    }
    function field(row, path) {
      let current = row;
      for (const part of path.split(".")) {
        if (current === undefined || current === null) return null;
        current = current[part];
      }
      return current === undefined ? null : current;
    }
    function buildSeries(history, defs) {
      return defs.map((def, index) => ({
        ...def,
        color: def.color || colors[index % colors.length],
        points: history.map(row => ({x: row.cumulativeGames || row.selfPlay?.games || 0, y: def.value(row)}))
          .filter(point => Number.isFinite(point.x) && Number.isFinite(point.y))
      }));
    }
    function renderLegend(id, series) {
      document.getElementById(id).innerHTML = series.map(s => `<span style="--legend-color:${s.color}">${s.label}</span>`).join("");
    }
    function drawChart(canvasId, legendId, history, defs, fixedMin=null, fixedMax=null) {
      const canvas = document.getElementById(canvasId);
      const ctx = canvas.getContext("2d");
      const rect = canvas.getBoundingClientRect();
      const ratio = window.devicePixelRatio || 1;
      canvas.width = Math.max(1, Math.floor(rect.width * ratio));
      canvas.height = Math.max(1, Math.floor(rect.height * ratio));
      ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
      const width = rect.width;
      const height = rect.height;
      ctx.clearRect(0, 0, width, height);
      const series = buildSeries(history, defs);
      renderLegend(legendId, series);
      const all = series.flatMap(s => s.points);
      if (all.length === 0) {
        ctx.fillStyle = "#607080";
        ctx.font = "12px ui-sans-serif, system-ui";
        ctx.fillText("No checkpoints yet", 14, 28);
        return;
      }
      const pad = {left: 44, right: 12, top: 12, bottom: 28};
      const minX = Math.min(...all.map(p => p.x));
      const maxX = Math.max(...all.map(p => p.x));
      let minY = fixedMin === null ? Math.min(...all.map(p => p.y)) : fixedMin;
      let maxY = fixedMax === null ? Math.max(...all.map(p => p.y)) : fixedMax;
      if (minY === maxY) { minY -= 1; maxY += 1; }
      const plotW = width - pad.left - pad.right;
      const plotH = height - pad.top - pad.bottom;
      const xScale = x => pad.left + (maxX === minX ? plotW / 2 : (x - minX) * plotW / (maxX - minX));
      const yScale = y => pad.top + (maxY - y) * plotH / (maxY - minY);
      ctx.strokeStyle = "#d8e0e7";
      ctx.lineWidth = 1;
      ctx.beginPath();
      for (let i = 0; i <= 4; i++) {
        const y = pad.top + i * plotH / 4;
        ctx.moveTo(pad.left, y);
        ctx.lineTo(width - pad.right, y);
      }
      ctx.stroke();
      ctx.fillStyle = "#607080";
      ctx.font = "11px ui-monospace, SFMono-Regular, Menlo, Consolas, monospace";
      for (let i = 0; i <= 4; i++) {
        const yValue = maxY - i * (maxY - minY) / 4;
        ctx.fillText(yValue.toFixed(maxY <= 2 ? 2 : 0), 4, pad.top + i * plotH / 4 + 4);
      }
      ctx.fillText(`${Math.round(minX).toLocaleString()}g`, pad.left, height - 7);
      ctx.fillText(`${Math.round(maxX).toLocaleString()}g`, Math.max(pad.left, width - pad.right - 78), height - 7);
      for (const s of series) {
        if (s.points.length === 0) continue;
        ctx.strokeStyle = s.color;
        ctx.fillStyle = s.color;
        ctx.lineWidth = 2;
        ctx.beginPath();
        s.points.forEach((p, i) => {
          const x = xScale(p.x), y = yScale(p.y);
          if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
        });
        ctx.stroke();
        for (const p of s.points) {
          ctx.beginPath();
          ctx.arc(xScale(p.x), yScale(p.y), 3, 0, Math.PI * 2);
          ctx.fill();
        }
      }
    }
    function renderCharts(history) {
      document.getElementById("historyCount").textContent = `${history.length} checkpoint${history.length === 1 ? "" : "s"}`;
      drawChart("strengthChart", "strengthLegend", history, [
        {label: "vs baseline %", value: row => rate(field(row, "validation.candidateVsBaseline.winRate"))},
        {label: "vs champion %", value: row => rate(field(row, "arena.candidateVsChampion.winRate"))}
      ], 0, 100);
      drawChart("sideChart", "sideLegend", history, [
        {label: "Druid vs baseline %", value: row => rate((scenario(row, "trained policy-value druid vs baseline zoo") || {}).player1WinRate)},
        {label: "Zoo vs baseline %", value: row => rate((scenario(row, "baseline druid vs trained policy-value zoo") || {}).player2WinRate)},
        {label: "PV mirror Druid %", value: row => rate((scenario(row, "trained policy-value mirror") || {}).player1WinRate)}
      ], 0, 100);
      drawChart("trainingChart", "trainingLegend", history, [
        {label: "policy val acc %", value: row => rate(field(row, "training.legalPolicyValidationAcc"))},
        {label: "legal value MSE", value: row => field(row, "training.legalValueValidationMse")},
        {label: "full-info value MSE", value: row => field(row, "training.fullInfoValueValidationMse")}
      ]);
      drawChart("throughputChart", "throughputLegend", history, [
        {label: "games/sec", value: row => field(row, "selfPlay.gamesPerSec")},
        {label: "errors", value: row => field(row, "selfPlay.errors")},
        {label: "unfinished", value: row => field(row, "selfPlay.unfinished")}
      ]);
    }
    async function refresh() {
      const data = await (await fetch("/api/status")).json();
      setDefaults(data.defaults || {});
      const running = data.running;
      const metrics = data.metrics || {};
      const progress = metrics.progress || {};
      document.getElementById("statusPill").classList.toggle("running", running);
      document.getElementById("statusText").textContent = running ? `Running · ${metrics.phase}` : (data.run ? `Stopped · ${metrics.phase}` : "Idle");
      document.getElementById("startBtn").disabled = running;
      document.getElementById("stopBtn").disabled = !running;
      document.getElementById("runId").textContent = data.run ? data.run.id : "No run";
      const done = Number(progress.games || 0);
      const total = Number(progress.gamesTotal || (data.run && data.run.games) || 0);
      document.getElementById("gamesMetric").textContent = `${done}/${total}`;
      document.getElementById("policyRowsMetric").textContent = progress.policyRows || 0;
      document.getElementById("avgMoveMetric").textContent = progress.avgMoveMs || "0.0";
      document.getElementById("nodesMetric").textContent = progress.nodes || 0;
      document.getElementById("barFill").style.width = total > 0 ? `${Math.min(100, done * 100 / total)}%` : "0%";
      renderFiles(data.files || {});
      renderCharts(data.history || []);
      document.getElementById("log").textContent = (data.logTail || []).join("\n");
    }
    document.getElementById("startBtn").addEventListener("click", startRun);
    document.getElementById("stopBtn").addEventListener("click", stopRun);
    refresh();
    setInterval(refresh, 2000);
  </script>
</body>
</html>
"""


class Handler(BaseHTTPRequestHandler):
    def log_message(self, format, *args):
        return

    def _json(self, value, status=200):
        payload = json.dumps(value).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)

    def _text(self, value, status=200, content_type="text/plain; charset=utf-8"):
        payload = value.encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)

    def do_GET(self):
        path = urlparse(self.path).path
        if path == "/":
            self._text(HTML, content_type="text/html; charset=utf-8")
        elif path == "/api/status":
            self._json(STATE.status())
        else:
            self._text("not found", status=404)

    def do_POST(self):
        path = urlparse(self.path).path
        length = int(self.headers.get("Content-Length", "0"))
        body = self.rfile.read(length).decode("utf-8") if length else "{}"
        try:
            data = json.loads(body or "{}")
        except json.JSONDecodeError:
            data = {}

        if path == "/api/start":
            try:
                self._json(STATE.start(data))
            except Exception as exc:
                self._text(str(exc), status=409)
        elif path == "/api/stop":
            self._json({"stopped": STATE.stop()})
        else:
            self._text("not found", status=404)


def daemonize(args):
    DASH_ROOT.mkdir(parents=True, exist_ok=True)
    child_args = [arg for arg in sys.argv[1:] if arg != "--daemon"]
    log_path = DASH_ROOT / "server.log"
    with open(log_path, "a", buffering=1, encoding="utf-8") as log:
        process = subprocess.Popen(
            [sys.executable, str(Path(__file__).resolve()), *child_args],
            cwd=str(REPO_ROOT),
            stdout=log,
            stderr=subprocess.STDOUT,
            start_new_session=True,
            text=True,
        )
    print(json.dumps({"pid": process.pid, "url": f"http://127.0.0.1:{args.port}", "log": str(log_path)}))


def serve(args):
    server = ThreadingHTTPServer((args.host, args.port), Handler)

    if args.start:
        params = default_start_params()
        params.update({
            "outputDir": args.output_dir,
            "iteration": args.iteration or next_iteration(resolve_path(args.output_dir, DEFAULT_ITERATION_ROOT)),
            "policy": args.policy,
            "games": args.games,
            "workers": args.workers,
            "seed": args.seed,
            "mctsSims": args.mcts_sims,
            "mctsCpuct": args.mcts_cpuct,
            "depth": args.depth,
            "width": args.width,
            "timeMs": args.time_ms,
            "epochs": args.epochs,
            "policyEpochs": args.policy_epochs,
            "benchmarkGames": args.benchmark_games,
            "arenaGames": args.arena_games,
        })
        STATE.start(params)

    print(f"Firebat dashboard listening on http://{args.host}:{args.port}", flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        STATE.stop()
        server.server_close()


def parse_args():
    defaults = default_start_params()
    parser = argparse.ArgumentParser(description="Local dashboard for Firebat Naxx self-play.")
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--daemon", action="store_true")
    parser.add_argument("--start", action="store_true")
    parser.add_argument("--run-job")
    parser.add_argument("--output-dir", default=defaults["outputDir"])
    parser.add_argument("--iteration", type=int, default=0)
    parser.add_argument("--policy", default=defaults["policy"])
    parser.add_argument("--games", type=int, default=defaults["games"])
    parser.add_argument("--workers", type=int, default=defaults["workers"])
    parser.add_argument("--seed", type=int, default=defaults["seed"])
    parser.add_argument("--mcts-sims", type=int, default=defaults["mctsSims"])
    parser.add_argument("--mcts-cpuct", type=float, default=defaults["mctsCpuct"])
    parser.add_argument("--depth", type=int, default=defaults["depth"])
    parser.add_argument("--width", type=int, default=defaults["width"])
    parser.add_argument("--time-ms", type=int, default=defaults["timeMs"])
    parser.add_argument("--epochs", type=int, default=defaults["epochs"])
    parser.add_argument("--policy-epochs", type=int, default=defaults["policyEpochs"])
    parser.add_argument("--benchmark-games", type=int, default=defaults["benchmarkGames"])
    parser.add_argument("--arena-games", type=int, default=defaults["arenaGames"])
    return parser.parse_args()


def main():
    args = parse_args()
    if args.run_job:
        run_parallel_job(args.run_job)
    elif args.daemon:
        daemonize(args)
    else:
        serve(args)


if __name__ == "__main__":
    main()
