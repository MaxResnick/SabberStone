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
using SabberStoneBasicAI.Nodes;
using SabberStoneBasicAI.Score;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;

namespace SabberStoneBasicAI.Bots
{
	public sealed class BaselinePolicy : IBotPolicy
	{
		private readonly IScore _score;

		public BaselinePolicy(string name, IScore score)
		{
			Name = name;
			_score = score;
			Evaluator = new ScoreEvaluatorAdapter($"{name} evaluator", score);
		}

		public string Name { get; }
		public IEvaluator Evaluator { get; }

		public List<int> Mulligan(Game game, Controller controller)
		{
			if (controller.Choice == null)
				return new List<int>();

			return _score.MulliganRule().Invoke(controller.Choice.Choices.Select(id => game.IdEntityDic[id]).ToList());
		}

		public BotTurnDecision SelectTurn(Game game, Controller controller, BotTurnContext context)
		{
			var watch = Stopwatch.StartNew();
			List<OptionNode> solutions = OptionNode.GetSolutions(
				game,
				controller.Id,
				_score,
				context.SearchConfig.MaxDepth,
				context.SearchConfig.MaxWidth);

			var tasks = new List<PlayerTask>();
			int score = 0;
			if (solutions.Count > 0)
			{
				OptionNode best = solutions.OrderByDescending(solution => solution.Score).First();
				best.PlayerTasks(ref tasks);
				score = best.Score;
			}

			if (tasks.Count == 0)
			{
				PlayerTask fallback = controller.Options().FirstOrDefault(task => !(task is ConcedeTask));
				if (fallback != null)
					tasks.Add(fallback);
			}

			watch.Stop();
			return new BotTurnDecision(tasks, score, watch.Elapsed, "baseline-option-node", solutions.Count);
		}
	}

	public sealed class ConstantEvaluator : IEvaluator
	{
		public ConstantEvaluator(string name, int score = 0)
		{
			Name = name;
			_score = score;
		}

		private readonly int _score;
		public string Name { get; }

		public EvaluationResult Evaluate(Game game, int playerId)
		{
			return new EvaluationResult(_score);
		}
	}

	public sealed class RandomActionPolicy : IBotPolicy
	{
		private readonly Random _random;
		private readonly int _maxActionsPerTurn;

		public RandomActionPolicy(string name, int seed, int maxActionsPerTurn = 80)
		{
			Name = name;
			_random = new Random(seed);
			_maxActionsPerTurn = Math.Max(1, maxActionsPerTurn);
			Evaluator = new ConstantEvaluator($"{name} evaluator");
		}

		public string Name { get; }
		public IEvaluator Evaluator { get; }

		public List<int> Mulligan(Game game, Controller controller)
		{
			if (controller.Choice == null)
				return new List<int>();

			return controller.Choice.Choices
				.Where(_ => _random.Next(2) == 0)
				.ToList();
		}

		public BotTurnDecision SelectTurn(Game game, Controller controller, BotTurnContext context)
		{
			var watch = Stopwatch.StartNew();
			var tasks = new List<PlayerTask>();
			Game simulation = game.Clone(resetRandomSeed: false);
			int actions = 0;

			while (simulation.State == SabberStoneCore.Enums.State.RUNNING &&
			       simulation.CurrentPlayer.Id == controller.Id &&
			       actions < _maxActionsPerTurn)
			{
				List<PlayerTask> options = simulation.CurrentPlayer.Options()
					.Where(task => !(task is ConcedeTask))
					.ToList();
				List<PlayerTask> playable = options
					.Where(task => !(task is EndTurnTask))
					.ToList();

				if (playable.Count == 0)
				{
					PlayerTask endTurn = options.FirstOrDefault(task => task is EndTurnTask);
					if (endTurn != null)
						tasks.Add(endTurn);
					break;
				}

				PlayerTask selected = playable[_random.Next(playable.Count)];
				tasks.Add(selected);
				if (!simulation.Process(selected))
					break;
				actions++;
			}

			if (simulation.State == SabberStoneCore.Enums.State.RUNNING &&
			    simulation.CurrentPlayer.Id == controller.Id &&
			    tasks.All(task => !(task is EndTurnTask)))
			{
				List<PlayerTask> options = simulation.CurrentPlayer.Options()
					.Where(task => !(task is ConcedeTask))
					.ToList();
				bool hasPlayableAction = options.Any(task => !(task is EndTurnTask));
				PlayerTask endTurn = options.FirstOrDefault(task => task is EndTurnTask);
				if (!hasPlayableAction && endTurn != null)
					tasks.Add(endTurn);
			}

			watch.Stop();
			return new BotTurnDecision(tasks, 0, watch.Elapsed, "random-actions-until-end-turn", tasks.Count);
		}
	}

	public sealed class SearchPolicy : IBotPolicy
	{
		private readonly Func<Game, Controller, List<int>> _mulligan;
		private readonly ISearch _search;

		public SearchPolicy(string name, IEvaluator evaluator, ISearch search, Func<Game, Controller, List<int>> mulligan)
		{
			Name = name;
			Evaluator = evaluator;
			_search = search;
			_mulligan = mulligan;
		}

		public string Name { get; }
		public IEvaluator Evaluator { get; }

		public List<int> Mulligan(Game game, Controller controller)
		{
			return _mulligan(game, controller);
		}

		public BotTurnDecision SelectTurn(Game game, Controller controller, BotTurnContext context)
		{
			return _search.Search(game, controller.Id, Evaluator, context.OpponentPolicy, context.SearchConfig);
		}
	}

	public sealed class PolicyValuePolicy : IPolicyValueBotPolicy
	{
		private readonly Func<Game, Controller, List<int>> _mulligan;
		private readonly ISearch _search;

		public PolicyValuePolicy(string name, IPolicyValueNet policyValueNet, Func<Game, Controller, List<int>> mulligan, ISearch search = null)
		{
			Name = name;
			PolicyValueNet = policyValueNet;
			Evaluator = new PolicyValueEvaluator(policyValueNet);
			_search = search ?? new MctsPolicyValueSearch(policyValueNet);
			_mulligan = mulligan;
		}

		public string Name { get; }
		public IEvaluator Evaluator { get; }
		public IPolicyValueNet PolicyValueNet { get; }

		public List<int> Mulligan(Game game, Controller controller)
		{
			return _mulligan(game, controller);
		}

		public BotTurnDecision SelectTurn(Game game, Controller controller, BotTurnContext context)
		{
			return _search.Search(game, controller.Id, Evaluator, context.OpponentPolicy, context.SearchConfig);
		}
	}

	public static class FirebatNaxxPolicies
	{
		public static IBotPolicy BaselineDruid()
		{
			return new BaselinePolicy("baseline-combo-druid", new ComboDruidScore());
		}

		public static IBotPolicy BaselineZoo()
		{
			return new BaselinePolicy("baseline-zoo-warlock", new ZooWarlockScore());
		}

		public static IBotPolicy RandomDruid(int seed)
		{
			return new RandomActionPolicy("random-combo-druid", seed);
		}

		public static IBotPolicy RandomZoo(int seed)
		{
			return new RandomActionPolicy("random-zoo-warlock", seed);
		}

		public static IBotPolicy CandidateDruid()
		{
			return new SearchPolicy(
				"candidate-combo-druid",
				new FirebatNaxxDruidEvaluator(),
				new AlternatingTurnSearch(),
				(game, controller) => controller.Choice == null
					? new List<int>()
					: new ComboDruidScore().MulliganRule().Invoke(controller.Choice.Choices.Select(id => game.IdEntityDic[id]).ToList()));
		}

		public static IBotPolicy CandidateZoo()
		{
			return new SearchPolicy(
				"candidate-zoo-warlock",
				new FirebatNaxxZooEvaluator(),
				new AlternatingTurnSearch(),
				(game, controller) => controller.Choice == null
					? new List<int>()
					: new ZooWarlockScore().MulliganRule().Invoke(controller.Choice.Choices.Select(id => game.IdEntityDic[id]).ToList()));
		}

		public static IPolicyValueBotPolicy PolicyValueDruid(bool fullInformation = false)
		{
			IPolicyValueNet net = new FirebatNaxxPolicyValueNet(FirebatNaxxSide.ComboDruid, fullInformation);
			return new PolicyValuePolicy(
				fullInformation ? "teacher-full-info-combo-druid" : "policy-value-combo-druid",
				net,
				(game, controller) => controller.Choice == null
					? new List<int>()
					: new ComboDruidScore().MulliganRule().Invoke(controller.Choice.Choices.Select(id => game.IdEntityDic[id]).ToList()));
		}

		public static IPolicyValueBotPolicy PolicyValueZoo(bool fullInformation = false)
		{
			IPolicyValueNet net = new FirebatNaxxPolicyValueNet(FirebatNaxxSide.ZooWarlock, fullInformation);
			return new PolicyValuePolicy(
				fullInformation ? "teacher-full-info-zoo-warlock" : "policy-value-zoo-warlock",
				net,
				(game, controller) => controller.Choice == null
					? new List<int>()
					: new ZooWarlockScore().MulliganRule().Invoke(controller.Choice.Choices.Select(id => game.IdEntityDic[id]).ToList()));
		}

		public static IPolicyValueBotPolicy TrainedPolicyValueDruid(string modelPath, bool fullInformation = false)
		{
			IPolicyValueNet net = new LinearPolicyValueNet(modelPath, FirebatNaxxSide.ComboDruid, fullInformation);
			return new PolicyValuePolicy(
				fullInformation ? "trained-full-info-combo-druid" : "trained-policy-value-combo-druid",
				net,
				(game, controller) => controller.Choice == null
					? new List<int>()
					: new ComboDruidScore().MulliganRule().Invoke(controller.Choice.Choices.Select(id => game.IdEntityDic[id]).ToList()));
		}

		public static IPolicyValueBotPolicy TrainedPolicyValueZoo(string modelPath, bool fullInformation = false)
		{
			IPolicyValueNet net = new LinearPolicyValueNet(modelPath, FirebatNaxxSide.ZooWarlock, fullInformation);
			return new PolicyValuePolicy(
				fullInformation ? "trained-full-info-zoo-warlock" : "trained-policy-value-zoo-warlock",
				net,
				(game, controller) => controller.Choice == null
					? new List<int>()
					: new ZooWarlockScore().MulliganRule().Invoke(controller.Choice.Choices.Select(id => game.IdEntityDic[id]).ToList()));
		}

		public static IPolicyValueBotPolicy PolicyValueLineSearchDruid(bool fullInformation = false)
		{
			IPolicyValueNet net = new FirebatNaxxPolicyValueNet(FirebatNaxxSide.ComboDruid, fullInformation);
			return new PolicyValuePolicy(
				fullInformation ? "teacher-full-info-lines-combo-druid" : "policy-value-lines-combo-druid",
				net,
				(game, controller) => controller.Choice == null
					? new List<int>()
					: new ComboDruidScore().MulliganRule().Invoke(controller.Choice.Choices.Select(id => game.IdEntityDic[id]).ToList()),
				new PolicyValueSearch(net));
		}

		public static IPolicyValueBotPolicy PolicyValueLineSearchZoo(bool fullInformation = false)
		{
			IPolicyValueNet net = new FirebatNaxxPolicyValueNet(FirebatNaxxSide.ZooWarlock, fullInformation);
			return new PolicyValuePolicy(
				fullInformation ? "teacher-full-info-lines-zoo-warlock" : "policy-value-lines-zoo-warlock",
				net,
				(game, controller) => controller.Choice == null
					? new List<int>()
					: new ZooWarlockScore().MulliganRule().Invoke(controller.Choice.Choices.Select(id => game.IdEntityDic[id]).ToList()),
				new PolicyValueSearch(net));
		}
	}

	internal sealed class FirebatNaxxPolicySet
	{
		public FirebatNaxxPolicySet(string name, IBotPolicy druid, IBotPolicy zoo)
		{
			Name = name;
			Druid = druid;
			Zoo = zoo;
		}

		public string Name { get; }
		public IBotPolicy Druid { get; }
		public IBotPolicy Zoo { get; }
	}

	internal static class FirebatNaxxPolicyFactory
	{
		public static FirebatNaxxPolicySet Create(string policy, string weightsPath, string namePrefix, long randomSeed = 1)
		{
			string normalized = (policy ?? "baseline").Trim().ToLowerInvariant();
			switch (normalized)
			{
				case "random":
				case "random-actions":
					return new FirebatNaxxPolicySet($"{namePrefix}-random", FirebatNaxxPolicies.RandomDruid(MixSeed(randomSeed, 17)), FirebatNaxxPolicies.RandomZoo(MixSeed(randomSeed, 29)));
				case "baseline":
				case "heuristic":
					return new FirebatNaxxPolicySet($"{namePrefix}-baseline", FirebatNaxxPolicies.BaselineDruid(), FirebatNaxxPolicies.BaselineZoo());
				case "candidate":
				case "search":
					return new FirebatNaxxPolicySet($"{namePrefix}-candidate", FirebatNaxxPolicies.CandidateDruid(), FirebatNaxxPolicies.CandidateZoo());
				case "pv":
				case "policy-value":
				case "mcts":
				case "mcts-pv":
				case "mcts-policy-value":
					return new FirebatNaxxPolicySet($"{namePrefix}-policy-value", FirebatNaxxPolicies.PolicyValueDruid(), FirebatNaxxPolicies.PolicyValueZoo());
				case "pv-lines":
				case "policy-value-lines":
					return new FirebatNaxxPolicySet($"{namePrefix}-policy-value-lines", FirebatNaxxPolicies.PolicyValueLineSearchDruid(), FirebatNaxxPolicies.PolicyValueLineSearchZoo());
				case "full-info-pv":
				case "full-information-pv":
				case "full-info-policy-value":
					return new FirebatNaxxPolicySet($"{namePrefix}-full-info-policy-value", FirebatNaxxPolicies.PolicyValueDruid(fullInformation: true), FirebatNaxxPolicies.PolicyValueZoo(fullInformation: true));
				case "trained-pv":
				case "trained-policy-value":
					if (String.IsNullOrWhiteSpace(weightsPath))
						throw new ArgumentException("A weights path is required for trained policy-value.", nameof(weightsPath));
					return new FirebatNaxxPolicySet($"{namePrefix}-trained-policy-value", FirebatNaxxPolicies.TrainedPolicyValueDruid(weightsPath), FirebatNaxxPolicies.TrainedPolicyValueZoo(weightsPath));
				case "trained-full-info-pv":
				case "trained-full-information-pv":
				case "trained-full-info-policy-value":
					if (String.IsNullOrWhiteSpace(weightsPath))
						throw new ArgumentException("A weights path is required for trained full-information policy-value.", nameof(weightsPath));
					return new FirebatNaxxPolicySet($"{namePrefix}-trained-full-info-policy-value", FirebatNaxxPolicies.TrainedPolicyValueDruid(weightsPath, fullInformation: true), FirebatNaxxPolicies.TrainedPolicyValueZoo(weightsPath, fullInformation: true));
				default:
					throw new ArgumentException($"Unknown policy '{policy}'. Use random, baseline, candidate, pv, full-info-pv, trained-pv, or trained-full-info-pv.", nameof(policy));
			}
		}

		private static int MixSeed(long seed, int salt)
		{
			return unchecked((int)(seed * 1103515245 + 12345 + salt * 1000003));
		}
	}
}
