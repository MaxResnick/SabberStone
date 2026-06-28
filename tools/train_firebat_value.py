#!/usr/bin/env python3
"""Train bootstrap linear policy/value models from Firebat rollout JSONL.

The model is intentionally small: value = tanh(w dot x).  It is meant as a
cheap initialization target before search-generated self-play data exists.
Policy heads are also linear softmax models over action features when policy
rows are present.
"""

from __future__ import annotations

import argparse
import json
import math
import random
from collections import Counter, defaultdict
from pathlib import Path
from typing import Any, Dict, Iterable, List, Sequence, Tuple


DRUID_DECK = [
    "FB_Champs_EX1_169",
    "FB_Champs_EX1_169",
    "CS2_013",
    "CS2_013",
    "EX1_154",
    "EX1_154",
    "CS2_011",
    "CS2_011",
    "CS2_012",
    "CS2_012",
    "FB_Champs_EX1_166",
    "FB_Champs_EX1_166",
    "EX1_571",
    "FB_Champs_EX1_165",
    "FB_Champs_EX1_165",
    "FB_Champs_NEW1_008",
    "FB_Champs_NEW1_008",
    "EX1_573",
    "EX1_058",
    "FP1_005",
    "FP1_005",
    "FB_Champs_EX1_005",
    "CS2_182",
    "CS2_182",
    "EX1_002",
    "EX1_284",
    "FP1_030",
    "FP1_008",
    "FP1_008",
    "EX1_110",
]

ZOO_DECK = [
    "EX1_319",
    "EX1_319",
    "EX1_316",
    "EX1_308",
    "EX1_308",
    "CS2_065",
    "CS2_065",
    "EX1_304",
    "EX1_310",
    "EX1_310",
    "FB_Champs_CS2_188",
    "FB_Champs_CS2_188",
    "FB_Champs_EX1_029",
    "FB_Champs_EX1_029",
    "FB_Champs_FP1_028",
    "FB_Champs_FP1_028",
    "EX1_162",
    "EX1_162",
    "FP1_002",
    "FP1_002",
    "FB_Champs_NEW1_019",
    "FB_Champs_NEW1_019",
    "FP1_007",
    "FP1_007",
    "FB_Champs_EX1_556",
    "FB_Champs_EX1_556",
    "EX1_046",
    "EX1_093",
    "EX1_093",
    "FP1_030",
]

CARD_IDS = sorted(set(DRUID_DECK + ZOO_DECK + ["GAME_005"]))
SCHEMA = "firebat_naxx_linear_value_v1"


def build_feature_schema() -> List[str]:
    features = [
        "bias",
        "turn_norm",
        "current_player_is_viewer",
        "viewer_is_combo_druid",
        "viewer_is_zoo_warlock",
    ]
    for prefix in ("viewer", "opponent"):
        features.extend(
            [
                f"{prefix}_hero_health_norm",
                f"{prefix}_hero_armor_norm",
                f"{prefix}_base_mana_norm",
                f"{prefix}_remaining_mana_norm",
                f"{prefix}_hand_count_norm",
                f"{prefix}_deck_count_norm",
                f"{prefix}_board_count_norm",
                f"{prefix}_board_attack_norm",
                f"{prefix}_board_health_norm",
                f"{prefix}_taunt_count_norm",
            ]
        )
    features.extend(
        [
            "hero_health_delta_norm",
            "board_attack_delta_norm",
            "board_health_delta_norm",
        ]
    )
    for prefix in ("viewer", "opponent"):
        for zone in ("hand", "deck", "board", "graveyard"):
            for card_id in CARD_IDS:
                features.append(f"{prefix}_{zone}_{card_id}")
    return features


FEATURE_SCHEMA = build_feature_schema()


def board_attack(controller: Dict[str, Any]) -> int:
    return sum(max(0, int(minion.get("attack", 0))) for minion in controller.get("board", []))


def board_health(controller: Dict[str, Any]) -> int:
    return sum(max(0, int(minion.get("health", 0))) for minion in controller.get("board", []))


def add_card_counts(features: Dict[str, float], prefix: str, card_ids: Iterable[str], normalizer: float = 2.0) -> None:
    for card_id, count in Counter(card_ids).items():
        features[f"{prefix}_{card_id}"] = count / normalizer


def add_controller_features(features: Dict[str, float], prefix: str, controller: Dict[str, Any]) -> None:
    board = controller.get("board", [])
    features[f"{prefix}_hero_health_norm"] = float(controller.get("heroHealth", 0)) / 30.0
    features[f"{prefix}_hero_armor_norm"] = float(controller.get("heroArmor", 0)) / 30.0
    features[f"{prefix}_base_mana_norm"] = float(controller.get("baseMana", 0)) / 10.0
    features[f"{prefix}_remaining_mana_norm"] = float(controller.get("remainingMana", 0)) / 10.0
    features[f"{prefix}_hand_count_norm"] = float(controller.get("handCount", 0)) / 10.0
    features[f"{prefix}_deck_count_norm"] = float(controller.get("deckCount", 0)) / 30.0
    features[f"{prefix}_board_count_norm"] = len(board) / 7.0
    features[f"{prefix}_board_attack_norm"] = board_attack(controller) / 30.0
    features[f"{prefix}_board_health_norm"] = board_health(controller) / 60.0
    features[f"{prefix}_taunt_count_norm"] = sum(1 for minion in board if minion.get("taunt")) / 7.0

    add_card_counts(features, f"{prefix}_hand", controller.get("handIds", []))
    add_card_counts(features, f"{prefix}_deck", controller.get("deckIds", []))
    add_card_counts(features, f"{prefix}_board", (minion.get("id", "") for minion in board))
    add_card_counts(features, f"{prefix}_graveyard", controller.get("graveyard", []))


def featurize(observation: Dict[str, Any]) -> List[float]:
    viewer = observation["viewer"]
    opponent = observation["opponent"]
    features: Dict[str, float] = {
        "bias": 1.0,
        "turn_norm": float(observation.get("turn", 0)) / 20.0,
        "current_player_is_viewer": 1.0
        if int(observation.get("currentPlayerId", -1)) == int(viewer.get("playerId", -2))
        else 0.0,
        "viewer_is_combo_druid": 1.0 if viewer.get("side") == "combo_druid" else 0.0,
        "viewer_is_zoo_warlock": 1.0 if viewer.get("side") == "zoo_warlock" else 0.0,
    }
    add_controller_features(features, "viewer", viewer)
    add_controller_features(features, "opponent", opponent)
    features["hero_health_delta_norm"] = (
        float(viewer.get("heroHealth", 0))
        + float(viewer.get("heroArmor", 0))
        - float(opponent.get("heroHealth", 0))
        - float(opponent.get("heroArmor", 0))
    ) / 30.0
    features["board_attack_delta_norm"] = (board_attack(viewer) - board_attack(opponent)) / 30.0
    features["board_health_delta_norm"] = (board_health(viewer) - board_health(opponent)) / 60.0
    return [features.get(name, 0.0) for name in FEATURE_SCHEMA]


def dot(weights: Sequence[float], values: Sequence[float]) -> float:
    return sum(w * x for w, x in zip(weights, values))


def train_model(
    rows: List[Tuple[int, List[float], float]],
    epochs: int,
    learning_rate: float,
    l2: float,
    holdout_mod: int,
    seed: int,
) -> Tuple[List[float], Dict[str, float]]:
    if not rows:
        return [0.0] * len(FEATURE_SCHEMA), {
            "trainRows": 0,
            "validationRows": 0,
            "trainMse": 0.0,
            "validationMse": 0.0,
        }

    train = [row for row in rows if holdout_mod <= 1 or row[0] % holdout_mod != 0]
    validation = [row for row in rows if holdout_mod > 1 and row[0] % holdout_mod == 0]
    if not train:
        train = rows[:]
    if not validation:
        validation = rows[:]

    weights = [0.0] * len(FEATURE_SCHEMA)
    rng = random.Random(seed)
    for epoch in range(max(1, epochs)):
        rng.shuffle(train)
        lr = learning_rate / (1.0 + epoch * 0.05)
        for _, x, y in train:
            score = dot(weights, x)
            pred = math.tanh(score)
            grad_common = (pred - y) * (1.0 - pred * pred)
            for i, value in enumerate(x):
                if value == 0.0 and weights[i] == 0.0:
                    continue
                weights[i] -= lr * (grad_common * value + l2 * weights[i])

    metrics = {
        "trainRows": len(train),
        "validationRows": len(validation),
        "trainMse": mse(weights, train),
        "validationMse": mse(weights, validation),
    }
    return weights, metrics


def mse(weights: Sequence[float], rows: Sequence[Tuple[int, List[float], float]]) -> float:
    if not rows:
        return 0.0
    total = 0.0
    for _, x, y in rows:
        err = math.tanh(dot(weights, x)) - y
        total += err * err
    return total / len(rows)


def load_rows(paths: Sequence[Path]) -> Dict[Tuple[str, str], List[Tuple[int, List[float], float]]]:
    rows: Dict[Tuple[str, str], List[Tuple[int, List[float], float]]] = defaultdict(list)
    for path in paths:
        with path.open("r", encoding="utf-8") as handle:
            for line in handle:
                if not line.strip():
                    continue
                row = json.loads(line)
                kind = row.get("kind")
                if kind not in ("legal_value", "full_info_value"):
                    continue
                side = row.get("side")
                if side not in ("combo_druid", "zoo_warlock"):
                    continue
                value = float(row.get("value", 0.0))
                game_seed = int(row.get("gameSeed", 0))
                rows[(kind, side)].append((game_seed, featurize(row["observation"]), value))
    return rows


PolicyAction = Tuple[Dict[str, float], float]
PolicyRow = Tuple[int, List[PolicyAction]]


def load_policy_rows(paths: Sequence[Path]) -> Dict[str, List[PolicyRow]]:
    rows: Dict[str, List[PolicyRow]] = defaultdict(list)
    for path in paths:
        with path.open("r", encoding="utf-8") as handle:
            for line in handle:
                if not line.strip():
                    continue
                row = json.loads(line)
                if row.get("kind") != "policy":
                    continue
                side = row.get("side")
                if side not in ("combo_druid", "zoo_warlock"):
                    continue
                actions: List[PolicyAction] = []
                for action in row.get("legalActions", []):
                    features = action.get("features", {})
                    if not isinstance(features, dict):
                        continue
                    actions.append(({str(k): float(v) for k, v in features.items()}, float(action.get("target", 0.0))))
                target_total = sum(max(0.0, target) for _, target in actions)
                if actions and target_total > 0:
                    normalized = [(features, max(0.0, target) / target_total) for features, target in actions]
                    rows[side].append((int(row.get("gameSeed", 0)), normalized))
    return rows


def build_action_feature_schema(rows_by_side: Dict[str, List[PolicyRow]]) -> List[str]:
    keys = set()
    for rows in rows_by_side.values():
        for _, actions in rows:
            for features, _ in actions:
                keys.update(features.keys())
    if not keys:
        return []
    ordered = ["bias"] if "bias" in keys else []
    ordered.extend(sorted(key for key in keys if key != "bias"))
    return ordered


def policy_vector(features: Dict[str, float], schema: Sequence[str]) -> List[float]:
    return [features.get(name, 0.0) for name in schema]


def softmax(logits: Sequence[float]) -> List[float]:
    if not logits:
        return []
    shift = max(logits)
    values = [math.exp(max(-40.0, value - shift)) for value in logits]
    total = sum(values)
    if total <= 0:
        return [1.0 / len(values)] * len(values)
    return [value / total for value in values]


def train_policy_model(
	rows: List[PolicyRow],
	action_schema: Sequence[str],
	epochs: int,
	learning_rate: float,
	l2: float,
	holdout_mod: int,
	seed: int,
) -> Tuple[List[float], Dict[str, float]]:
    if not rows or not action_schema:
        return [0.0] * len(action_schema), {
            "trainRows": 0,
            "validationRows": 0,
            "trainAccuracy": 0.0,
            "validationAccuracy": 0.0,
            "trainNll": 0.0,
            "validationNll": 0.0,
        }

    train = [row for row in rows if holdout_mod <= 1 or row[0] % holdout_mod != 0]
    validation = [row for row in rows if holdout_mod > 1 and row[0] % holdout_mod == 0]
    if not train:
        train = rows[:]
    if not validation:
        validation = rows[:]

    weights = [0.0] * len(action_schema)
    rng = random.Random(seed)
    for epoch in range(max(1, epochs)):
        rng.shuffle(train)
        lr = learning_rate / (1.0 + epoch * 0.05)
        for _, actions in train:
            xs = [policy_vector(features, action_schema) for features, _ in actions]
            targets = [target for _, target in actions]
            logits = [dot(weights, x) for x in xs]
            probs = softmax(logits)
            for x, prob, target in zip(xs, probs, targets):
                grad_common = prob - target
                for i, value in enumerate(x):
                    if value == 0.0 and weights[i] == 0.0:
                        continue
                    weights[i] -= lr * (grad_common * value + l2 * weights[i])

    metrics = {
        "trainRows": len(train),
        "validationRows": len(validation),
        "trainAccuracy": policy_accuracy(weights, train, action_schema),
        "validationAccuracy": policy_accuracy(weights, validation, action_schema),
        "trainNll": policy_nll(weights, train, action_schema),
        "validationNll": policy_nll(weights, validation, action_schema),
    }
    return weights, metrics


def policy_accuracy(weights: Sequence[float], rows: Sequence[PolicyRow], action_schema: Sequence[str]) -> float:
    if not rows:
        return 0.0
    correct = 0
    for _, actions in rows:
        xs = [policy_vector(features, action_schema) for features, _ in actions]
        targets = [target for _, target in actions]
        if not xs:
            continue
        predicted = max(range(len(xs)), key=lambda idx: dot(weights, xs[idx]))
        target = max(range(len(targets)), key=lambda idx: targets[idx])
        if predicted == target:
            correct += 1
    return correct / len(rows)


def policy_nll(weights: Sequence[float], rows: Sequence[PolicyRow], action_schema: Sequence[str]) -> float:
    if not rows:
        return 0.0
    total = 0.0
    for _, actions in rows:
        xs = [policy_vector(features, action_schema) for features, _ in actions]
        targets = [target for _, target in actions]
        probs = softmax([dot(weights, x) for x in xs])
        for prob, target in zip(probs, targets):
            if target > 0.0:
                total -= math.log(max(prob, 1e-12)) * target
    return total / len(rows)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", nargs="+", type=Path, help="Rollout JSONL file(s).")
    parser.add_argument("--output", type=Path, default=Path("firebat-naxx-linear-value.json"), help="Output model JSON.")
    parser.add_argument("--epochs", type=int, default=30)
    parser.add_argument("--learning-rate", type=float, default=0.03)
    parser.add_argument("--policy-epochs", type=int, default=None)
    parser.add_argument("--policy-learning-rate", type=float, default=None)
    parser.add_argument("--l2", type=float, default=0.0001)
    parser.add_argument("--holdout-mod", type=int, default=5)
    parser.add_argument("--seed", type=int, default=1)
    args = parser.parse_args()

    rows_by_model = load_rows(args.input)
    policy_rows_by_side = load_policy_rows(args.input)
    action_feature_schema = build_action_feature_schema(policy_rows_by_side)
    models = []
    for kind in ("legal_value", "full_info_value"):
        for side in ("combo_druid", "zoo_warlock"):
            weights, metrics = train_model(
                rows_by_model.get((kind, side), []),
                epochs=args.epochs,
                learning_rate=args.learning_rate,
                l2=args.l2,
                holdout_mod=args.holdout_mod,
                seed=args.seed + len(models) * 97,
            )
            model = {
                "kind": kind,
                "side": side,
                "weights": weights,
            }
            model.update(metrics)
            models.append(model)
            print(
                f"{kind}:{side} train={metrics['trainRows']} validation={metrics['validationRows']} "
                f"trainMse={metrics['trainMse']:.4f} validationMse={metrics['validationMse']:.4f}"
            )

    policy_models = []
    for side in ("combo_druid", "zoo_warlock"):
        weights, metrics = train_policy_model(
            policy_rows_by_side.get(side, []),
            action_feature_schema,
            epochs=args.policy_epochs if args.policy_epochs is not None else args.epochs,
            learning_rate=args.policy_learning_rate if args.policy_learning_rate is not None else args.learning_rate,
            l2=args.l2,
            holdout_mod=args.holdout_mod,
            seed=args.seed + 1009 + len(policy_models) * 97,
        )
        model = {
            "kind": "legal_policy",
            "side": side,
            "weights": weights,
        }
        model.update(metrics)
        policy_models.append(model)
        print(
            f"legal_policy:{side} train={metrics['trainRows']} validation={metrics['validationRows']} "
            f"trainAcc={metrics['trainAccuracy']:.3f} validationAcc={metrics['validationAccuracy']:.3f} "
            f"trainNll={metrics['trainNll']:.3f} validationNll={metrics['validationNll']:.3f}"
        )

    payload = {
        "schema": SCHEMA,
        "featureSchema": FEATURE_SCHEMA,
        "actionFeatureSchema": action_feature_schema,
        "models": models,
        "policyModels": policy_models,
    }
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("w", encoding="utf-8") as handle:
        json.dump(payload, handle, indent=2, sort_keys=True)
        handle.write("\n")
    print(f"wrote {args.output}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
