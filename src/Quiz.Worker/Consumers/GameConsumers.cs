using MassTransit;
using Quiz.Contracts.Commands;
using Quiz.Contracts.Events;
using Quiz.Worker.Engine;

namespace Quiz.Worker.Consumers;

public sealed class GameStartedConsumer(GameEngine engine) : IConsumer<GameStarted>
{
    public Task Consume(ConsumeContext<GameStarted> context) =>
        engine.StartGameAsync(context.Message.GameId, context.CancellationToken);
}

public sealed class CloseQuestionConsumer(GameEngine engine) : IConsumer<CloseQuestion>
{
    public Task Consume(ConsumeContext<CloseQuestion> context) =>
        engine.CloseQuestionAsync(context.Message.GameId, context.Message.QuestionIndex, context.CancellationToken);
}

public sealed class AdvanceGameConsumer(GameEngine engine) : IConsumer<AdvanceGame>
{
    public Task Consume(ConsumeContext<AdvanceGame> context) =>
        engine.AdvanceAsync(context.Message.GameId, context.Message.ExpectedQuestionIndex, context.CancellationToken);
}

public sealed class AnswerSubmittedConsumer(GameEngine engine) : IConsumer<AnswerSubmitted>
{
    public Task Consume(ConsumeContext<AnswerSubmitted> context)
    {
        var m = context.Message;
        return m.AnsweredCount >= m.PlayersCount
            ? engine.CloseQuestionAsync(m.GameId, m.QuestionIndex, context.CancellationToken)
            : Task.CompletedTask;
    }
}
