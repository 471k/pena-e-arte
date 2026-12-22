using FluentValidation;
using Pena_e_Arte.Application.ClientNotes.Commands;
using Pena_e_Arte.Application.ClientNotes.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Application.ClientNotes.Validators;

public class SaveClientNoteRequestValidator : AbstractValidator<SaveClientNoteRequest>
{
    public SaveClientNoteRequestValidator() =>
        RuleFor(x => x.Body).NotEmpty().WithMessage("Write the note first.")
            .MaximumLength(ClientNote.MaxBodyLength).WithMessage("A note can have at most 2,000 characters.");
}

public class GetClientNotesValidator : AbstractValidator<GetClientNotesQuery>
{
    public GetClientNotesValidator() => RuleFor(x => x.ClientId).NotEmpty();
}

public class AddClientNoteValidator : AbstractValidator<AddClientNoteCommand>
{
    public AddClientNoteValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty();
        RuleFor(x => x.Request).NotNull().SetValidator(new SaveClientNoteRequestValidator());
    }
}

public class EditClientNoteValidator : AbstractValidator<EditClientNoteCommand>
{
    public EditClientNoteValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty();
        RuleFor(x => x.NoteId).NotEmpty();
        RuleFor(x => x.Request).NotNull().SetValidator(new SaveClientNoteRequestValidator());
    }
}

public class DeleteClientNoteValidator : AbstractValidator<DeleteClientNoteCommand>
{
    public DeleteClientNoteValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty();
        RuleFor(x => x.NoteId).NotEmpty();
    }
}
