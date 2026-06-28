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
	public sealed class MctsPolicyValueSearch : ISearch
	{
		private readonly IPolicyValueNet _policyValueNet;

		public MctsPolicyValueSearch(IPolicyValueNet policyValueNet)
		{
			_policyValueNet = policyValueNet;
		}

		public string Name => "mcts-policy-value-search";

		public BotTurnDecision Search(Game game, int playerId, IEvaluator evaluator, IBotPolicy opponentPolicy, SearchConfig config)
		{
			var watch = Stopwatch.StartNew();
			int nodesVisited = 0;
			var root = new MctsNode(game.Clone(resetRandomSeed: false), null, 0);
			IPolicyValueNet opponentNet = (opponentPolicy as IPolicyValueBotPolicy)?.PolicyValueNet;
			int iterations = Math.Max(1, config.MctsIterations);
			int maxDepth = Math.Max(1, config.MaxDepth);

			for (int i = 0; i < iterations && watch.ElapsedMilliseconds < config.TimeBudgetMs; i++)
			{
				var path = new List<MctsNode> { root };
				MctsNode node = root;
				int depth = 0;

				while (node.IsExpanded && node.Children.Count > 0 && depth < maxDepth && node.Game.State == State.RUNNING)
				{
					node = SelectChild(node, playerId, config.MctsExploration);
					path.Add(node);
					depth++;
				}

				double value = Evaluate(node.Game, playerId, evaluator);
				if (node.Game.State == State.RUNNING && depth < maxDepth && !node.IsExpanded)
				{
					Expand(node, playerId, opponentNet, config.MaxWidth, ref nodesVisited);
					value = Evaluate(node.Game, playerId, evaluator);
				}

				foreach (MctsNode visited in path)
					visited.Backup(value);
			}

			if (!root.IsExpanded)
				Expand(root, playerId, opponentNet, config.MaxWidth, ref nodesVisited);
			if (root.Children.Count == 0)
				return Fallback(game, watch, nodesVisited);

			MctsNode best = root.Children
				.OrderByDescending(child => child.Visits)
				.ThenByDescending(child => child.Q)
				.First();
			watch.Stop();

			int score = (int)(best.Q * 100000);
			return new BotTurnDecision(new List<PlayerTask> { best.Action }, score, watch.Elapsed, Name, nodesVisited, VisitTargets(root));
		}

		private static MctsNode SelectChild(MctsNode node, int rootPlayerId, double exploration)
		{
			bool maximizing = node.Game.CurrentPlayer.Id == rootPlayerId;
			double parentVisits = Math.Max(1, node.Visits);
			return node.Children
				.OrderByDescending(child =>
				{
					double q = child.Visits == 0 ? 0 : child.Q;
					double u = Math.Max(0, exploration) * child.Prior * Math.Sqrt(parentVisits) / (1 + child.Visits);
					return (maximizing ? q : -q) + u;
				})
				.First();
		}

		private void Expand(MctsNode node, int rootPlayerId, IPolicyValueNet opponentNet, int maxWidth, ref int nodesVisited)
		{
			if (node.IsExpanded)
				return;
			node.IsExpanded = true;
			if (node.Game.State != State.RUNNING)
				return;

			List<PlayerTask> legalActions = node.Game.CurrentPlayer.Options()
				.Where(task => !(task is ConcedeTask))
				.ToList();
			if (legalActions.Count == 0)
				return;

			IPolicyValueNet actorNet = node.Game.CurrentPlayer.Id == rootPlayerId ? _policyValueNet : opponentNet;
			IReadOnlyDictionary<string, double> priors = actorNet?.Predict(node.Game, node.Game.CurrentPlayer.Id, legalActions).ActionPriors
			                                         ?? UniformPriors(legalActions);
			foreach (PlayerTask action in OrderActions(legalActions, priors, maxWidth))
			{
				Game clone = node.Game.Clone(resetRandomSeed: false);
				if (!clone.Process(action))
					continue;

				string key = FirebatNaxxPolicyValueNet.ActionKey(action);
				double prior = priors.TryGetValue(key, out double p) ? p : 0;
				node.Children.Add(new MctsNode(clone, action, Math.Max(0, prior)));
				nodesVisited++;
			}

			NormalizeChildPriors(node);
		}

		private static IEnumerable<PlayerTask> OrderActions(IReadOnlyList<PlayerTask> legalActions, IReadOnlyDictionary<string, double> priors, int maxWidth)
		{
			int limit = maxWidth <= 0 ? legalActions.Count : Math.Max(1, maxWidth);
			return legalActions
				.OrderByDescending(action => priors.TryGetValue(FirebatNaxxPolicyValueNet.ActionKey(action), out double prior) ? prior : 0)
				.Take(limit);
		}

		private static void NormalizeChildPriors(MctsNode node)
		{
			if (node.Children.Count == 0)
				return;

			double total = node.Children.Sum(child => child.Prior);
			if (total <= 0)
			{
				double uniform = 1.0 / node.Children.Count;
				foreach (MctsNode child in node.Children)
					child.Prior = uniform;
				return;
			}

			foreach (MctsNode child in node.Children)
				child.Prior /= total;
		}

		private static IReadOnlyDictionary<string, double> UniformPriors(IReadOnlyList<PlayerTask> legalActions)
		{
			if (legalActions.Count == 0)
				return new Dictionary<string, double>();
			double prior = 1.0 / legalActions.Count;
			var result = new Dictionary<string, double>();
			foreach (PlayerTask action in legalActions)
				result[FirebatNaxxPolicyValueNet.ActionKey(action)] = prior;
			return result;
		}

		private static double Evaluate(Game game, int rootPlayerId, IEvaluator evaluator)
		{
			if (game.State == State.COMPLETE)
			{
				PlayState result = game.ControllerById(rootPlayerId).PlayState;
				if (result == PlayState.WON)
					return 1.0;
				if (result == PlayState.LOST || result == PlayState.CONCEDED)
					return -1.0;
				if (result == PlayState.TIED)
					return 0.0;
			}

			return Math.Max(-1.0, Math.Min(1.0, evaluator.Evaluate(game, rootPlayerId).Score / 100000.0));
		}

		private static IReadOnlyDictionary<string, double> VisitTargets(MctsNode root)
		{
			int total = root.Children.Sum(child => child.Visits);
			if (total <= 0)
				return root.Children.ToDictionary(child => FirebatNaxxPolicyValueNet.ActionKey(child.Action), child => 1.0 / root.Children.Count);
			return root.Children.ToDictionary(child => FirebatNaxxPolicyValueNet.ActionKey(child.Action), child => child.Visits / (double)total);
		}

		private static BotTurnDecision Fallback(Game game, Stopwatch watch, int nodesVisited)
		{
			PlayerTask option = game.CurrentPlayer.Options().FirstOrDefault(task => !(task is ConcedeTask));
			watch.Stop();
			return new BotTurnDecision(option == null ? new List<PlayerTask>() : new List<PlayerTask> { option }, 0, watch.Elapsed, "mcts-fallback", nodesVisited);
		}

		private sealed class MctsNode
		{
			public MctsNode(Game game, PlayerTask action, double prior)
			{
				Game = game;
				Action = action;
				Prior = prior;
			}

			public Game Game { get; }
			public PlayerTask Action { get; }
			public double Prior { get; set; }
			public List<MctsNode> Children { get; } = new List<MctsNode>();
			public bool IsExpanded { get; set; }
			public int Visits { get; private set; }
			public double ValueSum { get; private set; }
			public double Q => Visits == 0 ? 0 : ValueSum / Visits;

			public void Backup(double value)
			{
				Visits++;
				ValueSum += value;
			}
		}
	}
}
