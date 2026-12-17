namespace Quiz.Contracts.Commands;


public sealed record CloseQuestion(Guid GameId, int QuestionIndex);

public sealed record AdvanceGame(Guid GameId, int ExpectedQuestionIndex);
