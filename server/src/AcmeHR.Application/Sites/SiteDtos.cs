namespace AcmeHR.Application.Sites;

/// <summary>All that people who aren't signed in get to see: which sites they can register for.</summary>
public record SiteOptionDto(Guid Id, string Name, string Location);

public record SiteDto(Guid Id, string Name, string Location, bool IsActive, int EmployeeCount);

public record CreateSiteRequest(string Name, string Location);

public record UpdateSiteRequest(string Name, string Location);

public record SetSiteActiveStatusRequest(bool IsActive);
