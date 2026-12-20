namespace RealEase.Application.Services;

public sealed class VisitScheduleConflictException : Exception
{
    public VisitScheduleConflictException() : base("Ya hay una visita programada para esa propiedad en un horario cercano.") { }
}
