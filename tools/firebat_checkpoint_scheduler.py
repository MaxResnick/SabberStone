#!/usr/bin/env python3
import argparse
import json
import subprocess
import sys
import time
from datetime import datetime
from pathlib import Path
from urllib import request, error


REPO_ROOT = Path(__file__).resolve().parents[1]
LOG_DIR = REPO_ROOT / "data" / "firebat-dashboard"


def dashboard_json(path, payload=None):
    url = f"http://127.0.0.1:8765{path}"
    if payload is None:
        return json.load(request.urlopen(url))
    body = json.dumps(payload).encode("utf-8")
    req = request.Request(url, data=body, headers={"Content-Type": "application/json"}, method="POST")
    return json.load(request.urlopen(req))


def wait_until_idle(log, poll_seconds):
    while True:
        status = dashboard_json("/api/status")
        if not status.get("running"):
            return status
        progress = status.get("metrics", {}).get("progress", {})
        log.write(
            f"waiting run={status.get('run', {}).get('id')} "
            f"games={progress.get('games', 0)}/{progress.get('gamesTotal', 0)} "
            f"errors={progress.get('errors', 0)}\n"
        )
        log.flush()
        time.sleep(poll_seconds)


def run_schedule(args):
    LOG_DIR.mkdir(parents=True, exist_ok=True)
    schedule_id = datetime.now().strftime("%Y%m%d-%H%M%S")
    log_path = LOG_DIR / f"checkpoint-schedule-{schedule_id}.log"
    chunks = []
    remaining = args.total_games
    while remaining > 0:
        count = min(args.checkpoint_games, remaining)
        chunks.append(count)
        remaining -= count

    with open(log_path, "a", buffering=1, encoding="utf-8") as log:
        log.write(
            f"schedule={schedule_id} totalGames={args.total_games} checkpointGames={args.checkpoint_games} "
            f"chunks={len(chunks)} workers={args.workers}\n"
        )
        completed = 0
        for index, games in enumerate(chunks, start=1):
            wait_until_idle(log, args.poll_seconds)
            payload = {
                "outputDir": args.output_dir,
                "policy": args.policy,
                "games": games,
                "workers": args.workers,
                "mctsSims": args.mcts_sims,
                "mctsCpuct": args.mcts_cpuct,
                "depth": args.depth,
                "width": args.width,
                "timeMs": args.time_ms,
                "epochs": args.epochs,
                "policyEpochs": args.policy_epochs,
                "benchmarkGames": args.benchmark_games,
                "arenaGames": args.arena_games,
            }
            log.write(f"starting chunk={index}/{len(chunks)} games={games} completedBefore={completed}\n")
            try:
                run = dashboard_json("/api/start", payload)
            except error.HTTPError as exc:
                message = exc.read().decode("utf-8", errors="replace")
                raise RuntimeError(f"dashboard start failed: {message}") from exc
            log.write(f"run={run.get('id')} iteration={run.get('iteration')} pid={run.get('pid')}\n")
            while True:
                status = dashboard_json("/api/status")
                progress = status.get("metrics", {}).get("progress", {})
                log.write(
                    f"progress chunk={index}/{len(chunks)} run={status.get('run', {}).get('id')} "
                    f"games={progress.get('games', 0)}/{progress.get('gamesTotal', 0)} "
                    f"errors={progress.get('errors', 0)} unfinished={progress.get('unfinished', 0)}\n"
                )
                if not status.get("running"):
                    run_info = status.get("run") or {}
                    log.write(
                        f"finished chunk={index}/{len(chunks)} run={run_info.get('id')} "
                        f"returnCode={run_info.get('returnCode')} metrics={status.get('files', {}).get('metrics', {}).get('path')}\n"
                    )
                    break
                log.flush()
                time.sleep(args.poll_seconds)
            completed += games
        log.write(f"complete schedule={schedule_id} totalGames={completed}\n")
    return log_path


def daemonize(args):
    LOG_DIR.mkdir(parents=True, exist_ok=True)
    child_args = [arg for arg in sys.argv[1:] if arg != "--daemon"]
    launcher_log = LOG_DIR / "checkpoint-scheduler-launcher.log"
    with open(launcher_log, "a", buffering=1, encoding="utf-8") as log:
        process = subprocess.Popen(
            [sys.executable, str(Path(__file__).resolve()), *child_args],
            cwd=str(REPO_ROOT),
            stdout=log,
            stderr=subprocess.STDOUT,
            start_new_session=True,
            text=True,
        )
    print(json.dumps({"pid": process.pid, "log": str(launcher_log)}))


def parse_args():
    parser = argparse.ArgumentParser(description="Schedule repeated Firebat dashboard self-play checkpoints.")
    parser.add_argument("--daemon", action="store_true")
    parser.add_argument("--total-games", type=int, default=20000)
    parser.add_argument("--checkpoint-games", type=int, default=1000)
    parser.add_argument("--workers", type=int, default=8)
    parser.add_argument("--output-dir", default="data/iterations")
    parser.add_argument("--policy", default="trained-pv")
    parser.add_argument("--mcts-sims", type=int, default=80)
    parser.add_argument("--mcts-cpuct", type=float, default=1.5)
    parser.add_argument("--depth", type=int, default=4)
    parser.add_argument("--width", type=int, default=32)
    parser.add_argument("--time-ms", type=int, default=1000)
    parser.add_argument("--epochs", type=int, default=8)
    parser.add_argument("--policy-epochs", type=int, default=8)
    parser.add_argument("--benchmark-games", type=int, default=100)
    parser.add_argument("--arena-games", type=int, default=100)
    parser.add_argument("--poll-seconds", type=int, default=15)
    return parser.parse_args()


def main():
    args = parse_args()
    if args.checkpoint_games < 1 or args.total_games < 1:
        raise SystemExit("total-games and checkpoint-games must be positive")
    if args.daemon:
        daemonize(args)
        return
    log_path = run_schedule(args)
    print(json.dumps({"log": str(log_path)}))


if __name__ == "__main__":
    main()
