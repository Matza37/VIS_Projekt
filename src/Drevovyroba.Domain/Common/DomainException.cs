namespace Drevovyroba.Domain.Common;

public class DomainException(string message) : Exception(message);

public class AuthorizationException(string message = "K této operaci nemáte oprávnění.") : DomainException(message);

public class NotFoundException(string message) : DomainException(message);
