using Hangfire;

namespace OCS.Api.Services;

public sealed class ExpiryProcessingJob(ExpiryProcessingService processing, SystemAuditContext auditContext)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public Task<int> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        auditContext.Initialize(nameof(ExpiryProcessingJob), Guid.NewGuid().ToString("N"));
        return processing.ExpireAsync(cancellationToken);
    }
}
