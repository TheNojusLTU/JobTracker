namespace JobTracker.Exceptions;

public sealed class ApplicationConcurrencyException(Exception innerException)
    : Exception("The application changed while it was being saved.", innerException);
