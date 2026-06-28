#region copyright
// SabberStone, Hearthstone Simulator in C# .NET Core
// Copyright (C) 2017-2019 SabberStone Team, darkfriend77 & rnilva
//
// SabberStone is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as
// published by the Free Software Foundation, either version 3 of the
// License.
// SabberStone is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU Affero General Public License for more details.
#endregion
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Tasks.PlayerTasks;

namespace SabberStoneBasicAI.Bots
{
	public sealed class AlternatingTurnSearch : ISearch
	{
		public string Name => "alternating-turn-search";

		public BotTurnDecision Search(Game game, int playerId, IEvaluator evaluator, IBotPolicy opponentPolicy, SearchConfig config)
		{
			var watch = Stopwatch.StartNew();
			int nodesVisited = 0;
			List<TurnLine> candidates = TurnLineEnumerator.Enumerate(
				game,
				playerId,
				evaluator,
				config.MaxDepth,
				config.MaxWidth,
				config.CandidateLines,
				watch,
				config.TimeBudgetMs,
				ref nodesVisited);

			if (candidates.Count == 0)
				return Fallback(game, watch, nodesVisited);

			TurnLine best = null;
			int bestScore = int.MinValue;
			foreach (TurnLine candidate in candidates)
			{
				if (watch.ElapsedMilliseconds >= config.TimeBudgetMs)
					break;

				int score = ScoreAfterOpponentReply(candidate.Game, playerId, evaluator, opponentPolicy, config.ForOpponent(), watch, config.TimeBudgetMs, ref nodesVisited);
				if (best == null || score > bestScore)
				{
					best = candidate;
					bestScore = score;
				}
			}

			if (best == null)
				best = candidates.OrderByDescending(candidate => candidate.Score).First();

			watch.Stop();
			return new BotTurnDecision(best.Tasks, bestScore, watch.Elapsed, Name, nodesVisited);
		}

		private static int ScoreAfterOpponentReply(Game game, int playerId, IEvaluator evaluator, IBotPolicy opponentPolicy,
			SearchConfig opponentConfig, Stopwatch watch, int totalTimeBudgetMs, ref int nodesVisited)
		{
			if (game.State != State.RUNNING || game.CurrentPlayer.Id == playerId || opponentPolicy == null)
				return evaluator.Evaluate(game, playerId).Score;

			int remainingMs = Math.Max(50, totalTimeBudgetMs - (int)watch.ElapsedMilliseconds);
			opponentConfig.TimeBudgetMs = Math.Min(opponentConfig.TimeBudgetMs, remainingMs);
			List<TurnLine> replies = TurnLineEnumerator.Enumerate(
				game,
				game.CurrentPlayer.Id,
				opponentPolicy.Evaluator,
				opponentConfig.MaxDepth,
				opponentConfig.MaxWidth,
				opponentConfig.CandidateLines,
				watch,
				totalTimeBudgetMs,
				ref nodesVisited);

			if (replies.Count == 0)
				return evaluator.Evaluate(game, playerId).Score;

			TurnLine opponentBest = replies.OrderByDescending(reply => reply.Score).First();
			return evaluator.Evaluate(opponentBest.Game, playerId).Score;
		}

		private static BotTurnDecision Fallback(Game game, Stopwatch watch, int nodesVisited)
		{
			PlayerTask option = game.CurrentPlayer.Options().FirstOrDefault(task => !(task is ConcedeTask));
			watch.Stop();
			return new BotTurnDecision(option == null ? new List<PlayerTask>() : new List<PlayerTask> { option }, 0, watch.Elapsed, "fallback", nodesVisited);
		}
	}

	internal sealed class TurnLine
	{
		public TurnLine(Game game, IReadOnlyList<PlayerTask> tasks, int score)
		{
			Game = game;
			Tasks = tasks;
			Score = score;
		}

		public Game Game { get; }
		public IReadOnlyList<PlayerTask> Tasks { get; }
		public int Score { get; }
	}

	internal static class TurnLineEnumerator
	{
		public static List<TurnLine> Enumerate(Game root, int playerId, IEvaluator evaluator, int maxDepth, int maxWidth,
			int maxLines, Stopwatch watch, int totalTimeBudgetMs, ref int nodesVisited)
		{
			var frontier = new List<TurnLine>
			{
				new TurnLine(root.Clone(resetRandomSeed: false), new List<PlayerTask>(), evaluator.Evaluate(root, playerId).Score)
			};
			var leaves = new List<TurnLine>();

			for (int depth = 0; depth < maxDepth && frontier.Count > 0; depth++)
			{
				var nextByHash = new Dictionary<string, TurnLine>();
				foreach (TurnLine line in frontier)
				{
					if (watch.ElapsedMilliseconds >= totalTimeBudgetMs)
						break;

					Game lineGame = line.Game;
					if (lineGame.State != State.RUNNING || lineGame.CurrentPlayer.Id != playerId)
					{
						leaves.Add(line);
						continue;
					}

					List<PlayerTask> options = lineGame.CurrentPlayer.Options()
						.Where(task => !(task is ConcedeTask))
						.ToList();

					if (options.Count == 0)
					{
						leaves.Add(line);
						continue;
					}

					foreach (PlayerTask option in options)
					{
						if (watch.ElapsedMilliseconds >= totalTimeBudgetMs)
							break;

						Game clone = lineGame.Clone(resetRandomSeed: false);
						if (!clone.Process(option))
							continue;

						nodesVisited++;
						var tasks = new List<PlayerTask>(line.Tasks) { option };
						int score = evaluator.Evaluate(clone, playerId).Score;
						var next = new TurnLine(clone, tasks, score);

						if (clone.State != State.RUNNING || clone.CurrentPlayer.Id != playerId || option is EndTurnTask)
						{
							leaves.Add(next);
							continue;
						}

						string hash = clone.Hash(GameTag.LAST_CARD_PLAYED, GameTag.ENTITY_ID);
						if (!nextByHash.TryGetValue(hash, out TurnLine existing) || next.Score > existing.Score)
							nextByHash[hash] = next;
					}
				}

				frontier = nextByHash.Values
					.OrderByDescending(line => line.Score)
					.Take(maxWidth)
					.ToList();
			}

			leaves.AddRange(frontier);
			return leaves
				.OrderByDescending(line => line.Score)
				.Take(maxLines)
				.ToList();
		}
	}
}
