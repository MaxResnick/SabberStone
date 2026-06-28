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
using System.IO;
using System.Linq;
using System.Text;
using SabberStoneBasicAI.Bots;
using SabberStoneBasicAI.Meta;
using SabberStoneBasicAI.Score;
using SabberStoneCore.Config;
using SabberStoneCore.Enums;
using SabberStoneCore.Model;
using SabberStoneCore.Model.Entities;
using SabberStoneCore.Tasks.PlayerTasks;
using SabberStoneCoreTest;
using Xunit;
using Generic = SabberStoneCore.Actions.Generic;

namespace SabberStoneCoreTest.BasicAI
{
	public class FirebatNaxxMatchupTest
	{
		[Fact]
		public void FirebatDecksHaveThirtyKnownCards()
		{
			Assert.Equal(30, Decks.FirebatNaxxComboDruid.Count);
			Assert.Equal(30, Decks.FirebatNaxxZooWarlock.Count);
			Assert.DoesNotContain(null, Decks.FirebatNaxxComboDruid);
			Assert.DoesNotContain(null, Decks.FirebatNaxxZooWarlock);
		}

		[Fact]
		public void OldForceOfNatureSummonsTemporaryChargeTreants()
		{
			Game game = CreateDruidGame();
			IPlayable force = Generic.DrawCard(game.CurrentPlayer, Cards.FromId("EX1_571"));
			force.Cost = 0;

			Assert.True(game.Process(PlayCardTask.Spell(game.CurrentPlayer, force)));

			Assert.Equal(3, game.Player1.BoardZone.Count);
			Assert.All(game.Player1.BoardZone, minion =>
			{
				Assert.Equal("FB_Champs_EX1_tk9", minion.Card.Id);
				Assert.True(minion.HasCharge);
			});

			game.EndTurn();

			Assert.Empty(game.Player1.BoardZone);
		}

		[Fact]
		public void OldUndertakerGainsAttackAndHealthFromDeathrattleSummon()
		{
			Game game = CreateWarlockGame();
			Minion undertaker = (Minion)Generic.DrawCard(game.CurrentPlayer, Cards.FromId("FB_Champs_FP1_028"));
			Minion creeper = (Minion)Generic.DrawCard(game.CurrentPlayer, Cards.FromId("FP1_002"));

			game.ProcessCard(undertaker, asZeroCost: true);
			game.ProcessCard(creeper, asZeroCost: true);

			Assert.Equal(2, undertaker.AttackDamage);
			Assert.Equal(3, undertaker.Health);
		}

		[Fact]
		public void OldAncientOfLoreDrawsTwoCards()
		{
			Game game = CreateDruidGame();
			IPlayable lore = Generic.DrawCard(game.CurrentPlayer, Cards.FromId("FB_Champs_NEW1_008"));
			int handCountBefore = game.CurrentPlayer.HandZone.Count;

			game.ProcessCard(lore, asZeroCost: true, chooseOne: 1);

			Assert.Equal(handCountBefore + 1, game.CurrentPlayer.HandZone.Count);
		}

		[Fact]
		public void ChampionshipKeeperUsesOldBodyAndKeeperOptions()
		{
			Game game = CreateDruidGame();
			IPlayable firstKeeper = Generic.DrawCard(game.CurrentPlayer, Cards.FromId("FB_Champs_EX1_166"));
			IPlayable mark = Generic.DrawCard(game.CurrentPlayer, Cards.FromId("CS2_009"));
			IPlayable secondKeeper = Generic.DrawCard(game.CurrentPlayer, Cards.FromId("FB_Champs_EX1_166"));

			Assert.Equal(2, firstKeeper.Card.ATK);
			Assert.Equal(4, firstKeeper.Card.Health);
			Assert.Equal("FB_Champs_EX1_166a", firstKeeper.ChooseOnePlayables[0].Card.Id);
			Assert.Equal("FB_Champs_EX1_166b", firstKeeper.ChooseOnePlayables[1].Card.Id);

			game.ProcessCard(firstKeeper, game.CurrentOpponent.Hero, asZeroCost: true, chooseOne: 1);
			Assert.Equal(28, game.CurrentOpponent.Hero.Health);

			game.ProcessCard(mark, game.CurrentPlayer.BoardZone[0], asZeroCost: true);
			Assert.Equal(6, game.CurrentPlayer.BoardZone[0].Health);

			game.ProcessCard(secondKeeper, game.CurrentPlayer.BoardZone[0], asZeroCost: true, chooseOne: 2);
			Assert.Equal(4, game.CurrentPlayer.BoardZone[0].Health);
		}

		[Fact]
		public void CandidateMirrorCompletesDeterministicSmokeGame()
		{
			var config = new SearchConfig
			{
				MaxDepth = 3,
				MaxWidth = 20,
				CandidateLines = 4,
				OpponentDepth = 2,
				OpponentResponseLines = 3,
				MctsIterations = 20,
				TimeBudgetMs = 500
			};

			FirebatNaxxScenarioResult scenario = FirebatNaxxBenchmarkRunner.RunCandidateMirror(1, 1, config);

			Assert.Single(scenario.Games);
			Assert.Equal(0, scenario.Errors);
			Assert.Equal(0, scenario.Unfinished);
			Assert.True(scenario.Player1Wins + scenario.Player2Wins + scenario.Ties == 1);
			Assert.True(scenario.AverageMoveMs < 500);
		}

		[Fact]
		public void FirebatMulliganPoliciesReturnCardsToKeep()
		{
			Game druidGame = CreateDruidGame();
			IPlayable innervate = Generic.DrawCard(druidGame.CurrentPlayer, Cards.FromId("FB_Champs_EX1_169"));
			IPlayable wrath = Generic.DrawCard(druidGame.CurrentPlayer, Cards.FromId("EX1_154"));
			IPlayable cenarius = Generic.DrawCard(druidGame.CurrentPlayer, Cards.FromId("EX1_573"));

			var druidKeep = new ComboDruidScore().MulliganRule().Invoke(new[] { innervate, wrath, cenarius }.ToList());

			Assert.Contains(innervate.Id, druidKeep);
			Assert.Contains(wrath.Id, druidKeep);
			Assert.DoesNotContain(cenarius.Id, druidKeep);

			Game warlockGame = CreateWarlockGame();
			IPlayable flameImp = Generic.DrawCard(warlockGame.CurrentPlayer, Cards.FromId("EX1_319"));
			IPlayable undertaker = Generic.DrawCard(warlockGame.CurrentPlayer, Cards.FromId("FB_Champs_FP1_028"));
			IPlayable soulfire = Generic.DrawCard(warlockGame.CurrentPlayer, Cards.FromId("EX1_308"));

			var zooKeep = new ZooWarlockScore().MulliganRule().Invoke(new[] { flameImp, undertaker, soulfire }.ToList());

			Assert.Contains(flameImp.Id, zooKeep);
			Assert.Contains(undertaker.Id, zooKeep);
			Assert.DoesNotContain(soulfire.Id, zooKeep);
		}

		[Fact]
		public void RandomPolicyDoesNotEndTurnWhenActionCapLeavesPlayableActions()
		{
			Game game = CreateDruidGame();
			var policy = new RandomActionPolicy("test-random", seed: 19, maxActionsPerTurn: 1);

			Assert.Contains(game.CurrentPlayer.Options(), task => !(task is EndTurnTask) && !(task is ConcedeTask));

			BotTurnDecision decision = policy.SelectTurn(game, game.CurrentPlayer, new BotTurnContext(new SearchConfig(), null));

			Assert.DoesNotContain(decision.Tasks, task => task is EndTurnTask);
			Assert.Single(decision.Tasks);
		}

		[Fact]
		public void HiddenStatePredictorBuildsBeliefFromPublicInformation()
		{
			Game game = FirebatNaxxGameFactory.Create(7);
			game.StartGame();

			var predictor = new FirebatNaxxHiddenStatePredictor(sampleCount: 4);
			HiddenStateBelief belief = predictor.Predict(game, game.Player1.Id);

			Assert.Equal(game.Player2.HandZone.Count, belief.ObservedHandSize);
			Assert.Equal(30, belief.UnknownCounts.Values.Sum());
			Assert.Equal(4, belief.Samples.Count);
			Assert.Equal(belief.ObservedHandSize, belief.ExpectedHandCounts.Values.Sum(), 3);
			Assert.All(belief.UnknownCounts.Keys, cardId => Assert.Contains(Decks.FirebatNaxxZooWarlock, card => card.Id == cardId));
		}

		[Fact]
		public void PolicyValueNetsProduceLegalAndFullInformationPredictions()
		{
			Game game = FirebatNaxxGameFactory.Create(11);
			game.StartGame();
			game.Process(ChooseTask.Mulligan(game.Player1, new System.Collections.Generic.List<int>()));
			game.Process(ChooseTask.Mulligan(game.Player2, new System.Collections.Generic.List<int>()));
			game.MainReady();

			FirebatNaxxSide side = game.CurrentPlayer.HeroClass == CardClass.DRUID
				? FirebatNaxxSide.ComboDruid
				: FirebatNaxxSide.ZooWarlock;
			var legalNet = new FirebatNaxxPolicyValueNet(side);
			var fullInfoNet = new FirebatNaxxPolicyValueNet(side, fullInformation: true);
			var legalActions = game.CurrentPlayer.Options().Where(task => !(task is ConcedeTask)).ToList();

			PolicyValuePrediction legal = legalNet.Predict(game, game.CurrentPlayer.Id, legalActions);
			PolicyValuePrediction fullInfo = fullInfoNet.Predict(game, game.CurrentPlayer.Id, legalActions);

			Assert.InRange(legal.Value, -1.0, 1.0);
			Assert.InRange(fullInfo.Value, -1.0, 1.0);
			Assert.NotEmpty(legal.ActionPriors);
			Assert.Contains("belief_expected_opponent_reach", legal.Features.Keys);
			Assert.Contains("full_info_opponent_reach", fullInfo.Features.Keys);
		}

		[Fact]
		public void LinearPolicyValueNetLoadsExportedWeights()
		{
			string path = Path.Combine(Path.GetTempPath(), "firebat-linear-value-" + Path.GetRandomFileName() + ".json");
			try
			{
				File.WriteAllText(path, BuildLinearModelJson("legal_value", "combo_druid", 0.25));
				Game game = CreateDruidGame();
				var net = new LinearPolicyValueNet(path, FirebatNaxxSide.ComboDruid);
				PolicyValuePrediction prediction = net.Predict(game, game.CurrentPlayer.Id, game.CurrentPlayer.Options().Where(task => !(task is ConcedeTask)).ToList());

				Assert.InRange(prediction.Value, 0.20, 0.30);
				Assert.NotEmpty(prediction.ActionPriors);
				Assert.Contains("bias", prediction.Features.Keys);
			}
			finally
			{
				if (File.Exists(path))
					File.Delete(path);
			}
		}

		[Fact]
		public void LinearPolicyValueNetUsesExportedPolicyHead()
		{
			string path = Path.Combine(Path.GetTempPath(), "firebat-linear-policy-value-" + Path.GetRandomFileName() + ".json");
			try
			{
				File.WriteAllText(path, BuildLinearPolicyModelJson());
				Game game = CreateDruidGame();
				var net = new LinearPolicyValueNet(path, FirebatNaxxSide.ComboDruid);
				var legalActions = game.CurrentPlayer.Options().Where(task => !(task is ConcedeTask)).ToList();

				Assert.Contains(legalActions, task => task is PlayCardTask);
				Assert.Contains(legalActions, task => task is EndTurnTask);

				PolicyValuePrediction prediction = net.Predict(game, game.CurrentPlayer.Id, legalActions);
				double playCardPrior = legalActions
					.Where(task => task is PlayCardTask)
					.Sum(task => prediction.ActionPriors[FirebatNaxxPolicyValueNet.ActionKey(task)]);
				double endTurnPrior = legalActions
					.Where(task => task is EndTurnTask)
					.Sum(task => prediction.ActionPriors[FirebatNaxxPolicyValueNet.ActionKey(task)]);

				Assert.True(playCardPrior > endTurnPrior);
			}
			finally
			{
				if (File.Exists(path))
					File.Delete(path);
			}
		}

		[Fact]
		public void PolicyValueMirrorCompletesDeterministicSmokeGame()
		{
			var config = new SearchConfig
			{
				MaxDepth = 3,
				MaxWidth = 20,
				CandidateLines = 4,
				OpponentDepth = 2,
				OpponentResponseLines = 3,
				MctsIterations = 20,
				TimeBudgetMs = 500
			};

			FirebatNaxxScenarioResult scenario = FirebatNaxxBenchmarkRunner.RunPolicyValueMirror(1, 2, config);

			Assert.Single(scenario.Games);
			Assert.Equal(0, scenario.Errors);
			Assert.Equal(0, scenario.Unfinished);
			Assert.True(scenario.Player1Wins + scenario.Player2Wins + scenario.Ties == 1);
			Assert.True(scenario.AverageMoveMs < 500);
		}

		[Fact]
		public void PolicyValueSearchProducesRootActionTargetDistribution()
		{
			Game game = CreateDruidGame();
			var policy = FirebatNaxxPolicies.PolicyValueDruid();
			BotTurnDecision decision = policy.SelectTurn(game, game.CurrentPlayer, new BotTurnContext(new SearchConfig
			{
				MaxDepth = 3,
				MaxWidth = 20,
				CandidateLines = 6,
				OpponentDepth = 2,
				OpponentResponseLines = 3,
				MctsIterations = 24,
				TimeBudgetMs = 500
			}, FirebatNaxxPolicies.PolicyValueZoo()));

			Assert.NotEmpty(decision.Tasks);
			Assert.Equal("mcts-policy-value-search", decision.SearchName);
			Assert.NotEmpty(decision.RootActionTargets);
			Assert.Contains(FirebatNaxxPolicyValueNet.ActionKey(decision.Tasks[0]), decision.RootActionTargets.Keys);
			Assert.InRange(decision.RootActionTargets.Values.Sum(), 0.99, 1.01);
			Assert.All(decision.RootActionTargets.Values, value => Assert.InRange(value, 0.0, 1.0));
		}

		[Fact]
		public void RandomRolloutGeneratorWritesDeterministicTrainingRows()
		{
			string firstPath = Path.Combine(Path.GetTempPath(), "firebat-rollouts-a-" + Path.GetRandomFileName() + ".jsonl");
			string secondPath = Path.Combine(Path.GetTempPath(), "firebat-rollouts-b-" + Path.GetRandomFileName() + ".jsonl");
			try
			{
				var config = new RandomRolloutDatasetConfig
				{
					Games = 1,
					Seed = 17,
					MaxTurns = 20,
					MaxActionsPerTurn = 50,
					OutputPath = firstPath
				};
				RandomRolloutDatasetResult first = RandomRolloutDatasetGenerator.Generate(config);
				config.OutputPath = secondPath;
				RandomRolloutDatasetResult second = RandomRolloutDatasetGenerator.Generate(config);

				string firstOutput = File.ReadAllText(firstPath);
				string secondOutput = File.ReadAllText(secondPath);
				string[] lines = File.ReadAllLines(firstPath);

				Assert.Equal(firstOutput, secondOutput);
				Assert.True(first.RowsWritten > 0);
				Assert.Equal(first.RowsWritten, second.RowsWritten);
				Assert.Equal(first.RowsWritten, lines.Length);
				Assert.Equal(first.LegalValueRows, first.FullInfoValueRows);
				Assert.Equal(first.LegalValueRows, first.HiddenStateRows);
				Assert.Contains(lines, line => line.Contains("\"kind\":\"legal_value\""));
				Assert.Contains(lines, line => line.Contains("\"kind\":\"full_info_value\""));
				Assert.Contains(lines, line => line.Contains("\"kind\":\"hidden_state\""));
				Assert.Contains(lines, line => line.Contains("\"value\":"));
				Assert.Contains(lines, line => line.Contains("\"target\":{\"hiddenPlayerId\""));
			}
			finally
			{
				if (File.Exists(firstPath))
					File.Delete(firstPath);
				if (File.Exists(secondPath))
					File.Delete(secondPath);
			}
		}

		[Fact]
		public void SelfPlayRolloutGeneratorWritesTrainingRows()
		{
			string firstPath = Path.Combine(Path.GetTempPath(), "firebat-selfplay-a-" + Path.GetRandomFileName() + ".jsonl");
			string secondPath = Path.Combine(Path.GetTempPath(), "firebat-selfplay-b-" + Path.GetRandomFileName() + ".jsonl");
			try
			{
				var config = new SelfPlayRolloutDatasetConfig
				{
					Games = 1,
					Seed = 23,
					MaxTurns = 30,
					MaxDecisions = 120,
					OutputPath = firstPath,
					Policy = "baseline",
					SearchConfig = new SearchConfig
					{
						MaxDepth = 3,
						MaxWidth = 20,
						CandidateLines = 4,
						OpponentDepth = 2,
						OpponentResponseLines = 3,
						TimeBudgetMs = 500
					}
				};
				SelfPlayRolloutDatasetResult first = SelfPlayRolloutDatasetGenerator.Generate(config);
				config.OutputPath = secondPath;
				SelfPlayRolloutDatasetResult second = SelfPlayRolloutDatasetGenerator.Generate(config);

				string[] lines = File.ReadAllLines(firstPath);

				Assert.Equal(0, first.Errors);
				Assert.Equal(0, second.Errors);
				Assert.Equal(1, first.CompletedGames + first.UnfinishedGames);
				Assert.Equal(1, second.CompletedGames + second.UnfinishedGames);
				Assert.True(first.Decisions > 0);
				Assert.True(second.Decisions > 0);
				Assert.True(first.ActionsPlayed > 0);
				Assert.True(second.ActionsPlayed > 0);
				Assert.True(first.RowsWritten > 0);
				Assert.True(second.RowsWritten > 0);
				Assert.Equal(first.RowsWritten, lines.Length);
				Assert.Equal(first.LegalValueRows, first.FullInfoValueRows);
				Assert.Equal(first.LegalValueRows, first.HiddenStateRows);
				Assert.Contains(lines, line => line.Contains("\"policy\":\"selfplay-baseline\""));
				Assert.Contains(lines, line => line.Contains("\"kind\":\"policy\""));
				Assert.Contains(lines, line => line.Contains("\"kind\":\"legal_value\""));
				Assert.Contains(lines, line => line.Contains("\"kind\":\"full_info_value\""));
				Assert.Contains(lines, line => line.Contains("\"kind\":\"hidden_state\""));
				Assert.True(first.PolicyRows > 0);
			}
			finally
			{
				if (File.Exists(firstPath))
					File.Delete(firstPath);
				if (File.Exists(secondPath))
					File.Delete(secondPath);
			}
		}

		[Fact]
		public void TerminalViewerPrintsAsciiGameState()
		{
			var writer = new StringWriter();
			var result = FirebatNaxxTerminalViewer.Show(new FirebatNaxxTerminalViewerConfig
			{
				Seed = 31,
				Policy = "baseline",
				MaxTurns = 1,
				MaxDecisions = 1,
				SearchConfig = new SearchConfig
				{
					MaxDepth = 2,
					MaxWidth = 10,
					CandidateLines = 2,
					OpponentDepth = 1,
					OpponentResponseLines = 1,
					TimeBudgetMs = 200
				}
			}, writer);

			string output = writer.ToString();

			Assert.Null(result.Error);
			Assert.Equal(1, result.Decisions);
			Assert.Contains("Firebat Naxx game viewer", output);
			Assert.Contains("--- Initial state ---", output);
			Assert.Contains("+-Firebat", output);
			Assert.Contains("decision score=", output);
			Assert.Contains("Result:", output);
		}

		[Fact]
		public void RandomPolicyViewerPrintsTrainedEvaluationSpot()
		{
			string path = Path.Combine(Path.GetTempPath(), "firebat-linear-value-bundle-" + Path.GetRandomFileName() + ".json");
			try
			{
				File.WriteAllText(path, BuildLinearModelBundleJson(0.25));
				var writer = new StringWriter();
				FirebatNaxxTerminalViewerResult result = FirebatNaxxTerminalViewer.Show(new FirebatNaxxTerminalViewerConfig
				{
					Seed = 37,
					Policy = "random",
					EvaluationDecision = 2,
					EvaluationPolicy = "trained-pv",
					EvaluationWeightsPath = path,
					MaxTurns = 5,
					MaxDecisions = 5
				}, writer);

				string output = writer.ToString();

				Assert.Null(result.Error);
				Assert.Equal(1, result.Decisions);
				Assert.Contains("policy=viewer-random", output);
				Assert.Contains("evalPolicy=eval-trained-policy-value", output);
				Assert.Contains("--- Evaluation spot before decision 2 ---", output);
				Assert.Contains("linear-legal_value-combo_druid-policy-value-net evaluator", output);
				Assert.Contains("linear-legal_value-zoo_warlock-policy-value-net evaluator", output);
				Assert.Contains("value=0.245", output);
			}
			finally
			{
				if (File.Exists(path))
					File.Delete(path);
			}
		}

		[Fact]
		public void RandomPolicyViewerPrintsTrainedFullInformationEvaluationSpot()
		{
			string path = Path.Combine(Path.GetTempPath(), "firebat-linear-value-full-info-bundle-" + Path.GetRandomFileName() + ".json");
			try
			{
				File.WriteAllText(path, BuildLinearModelBundleJson(0.25));
				var writer = new StringWriter();
				FirebatNaxxTerminalViewerResult result = FirebatNaxxTerminalViewer.Show(new FirebatNaxxTerminalViewerConfig
				{
					Seed = 37,
					Policy = "random",
					EvaluationDecision = 2,
					EvaluationPolicy = "trained-full-info-pv",
					EvaluationWeightsPath = path,
					MaxTurns = 5,
					MaxDecisions = 5
				}, writer);

				string output = writer.ToString();

				Assert.Null(result.Error);
				Assert.Contains("evalPolicy=eval-trained-full-info-policy-value", output);
				Assert.Contains("linear-full_info_value-combo_druid-policy-value-net evaluator", output);
				Assert.Contains("linear-full_info_value-zoo_warlock-policy-value-net evaluator", output);
				Assert.Contains("value=0.245", output);
			}
			finally
			{
				if (File.Exists(path))
					File.Delete(path);
			}
		}

		private static Game CreateDruidGame()
		{
			return CreateGame(CardClass.DRUID);
		}

		private static Game CreateWarlockGame()
		{
			return CreateGame(CardClass.WARLOCK);
		}

		private static Game CreateGame(CardClass playerClass)
		{
			var game = new Game(new GameConfig
			{
				StartPlayer = 1,
				Player1HeroClass = playerClass,
				Player2HeroClass = CardClass.WARLOCK,
				FillDecks = true,
				FillDecksPredictably = true
			});
			game.StartGame();
			game.Player1.BaseMana = 10;
			game.Player2.BaseMana = 10;
			return game;
		}

		private static string BuildLinearModelJson(string kind, string side, double biasWeight)
		{
			var sb = new StringBuilder();
			sb.Append("{\"schema\":\"firebat_naxx_linear_value_v1\",\"featureSchema\":[");
			for (int i = 0; i < FirebatNaxxFeatureExtractor.FeatureSchema.Count; i++)
			{
				if (i > 0)
					sb.Append(',');
				sb.Append('"').Append(FirebatNaxxFeatureExtractor.FeatureSchema[i]).Append('"');
			}
			sb.Append("],\"models\":[{\"kind\":\"").Append(kind).Append("\",\"side\":\"").Append(side).Append("\",\"weights\":[");
			for (int i = 0; i < FirebatNaxxFeatureExtractor.FeatureSchema.Count; i++)
			{
				if (i > 0)
					sb.Append(',');
				sb.Append(i == 0 ? biasWeight.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0");
			}
			sb.Append("]}]}");
			return sb.ToString();
		}

		private static string BuildLinearModelBundleJson(double biasWeight)
		{
			var sb = new StringBuilder();
			sb.Append("{\"schema\":\"firebat_naxx_linear_value_v1\",\"featureSchema\":[");
			for (int i = 0; i < FirebatNaxxFeatureExtractor.FeatureSchema.Count; i++)
			{
				if (i > 0)
					sb.Append(',');
				sb.Append('"').Append(FirebatNaxxFeatureExtractor.FeatureSchema[i]).Append('"');
			}
			sb.Append("],\"models\":[");
			string[] kinds = { "legal_value", "full_info_value" };
			string[] sides = { "combo_druid", "zoo_warlock" };
			bool first = true;
			foreach (string kind in kinds)
			{
				foreach (string side in sides)
				{
					if (!first)
						sb.Append(',');
					first = false;
					sb.Append("{\"kind\":\"").Append(kind).Append("\",\"side\":\"").Append(side).Append("\",\"weights\":[");
					for (int i = 0; i < FirebatNaxxFeatureExtractor.FeatureSchema.Count; i++)
					{
						if (i > 0)
							sb.Append(',');
						sb.Append(i == 0 ? biasWeight.ToString(System.Globalization.CultureInfo.InvariantCulture) : "0");
					}
					sb.Append("]}");
				}
			}
			sb.Append("]}");
			return sb.ToString();
		}

		private static string BuildLinearPolicyModelJson()
		{
			var sb = new StringBuilder();
			sb.Append("{\"schema\":\"firebat_naxx_linear_value_v1\",\"featureSchema\":[");
			for (int i = 0; i < FirebatNaxxFeatureExtractor.FeatureSchema.Count; i++)
			{
				if (i > 0)
					sb.Append(',');
				sb.Append('"').Append(FirebatNaxxFeatureExtractor.FeatureSchema[i]).Append('"');
			}
			sb.Append("],\"actionFeatureSchema\":[\"bias\",\"type_end_turn\",\"type_play_card\"],");
			sb.Append("\"models\":[{\"kind\":\"legal_value\",\"side\":\"combo_druid\",\"weights\":[");
			for (int i = 0; i < FirebatNaxxFeatureExtractor.FeatureSchema.Count; i++)
			{
				if (i > 0)
					sb.Append(',');
				sb.Append(i == 0 ? "0.1" : "0");
			}
			sb.Append("]}],\"policyModels\":[{\"kind\":\"legal_policy\",\"side\":\"combo_druid\",\"weights\":[0,-4,4]}]}");
			return sb.ToString();
		}
	}
}
