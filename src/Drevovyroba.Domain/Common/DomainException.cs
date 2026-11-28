namespace Drevovyroba.Domain.Common;

/// <summary>Porušení business pravidla. Text je bezpečný pro zobrazení uživateli.</summary>
public class DomainException(string message) : Exception(message);

/// <summary>Uživatel nemá oprávnění k operaci (web vrací HTTP 403).</summary>
public class AuthorizationException(string message = "K této operaci nemáte oprávnění.") : DomainException(message);

/// <summary>Požadovaný záznam neexistuje (web vrací HTTP 404).</summary>
public class NotFoundException(string message) : DomainException(message);
