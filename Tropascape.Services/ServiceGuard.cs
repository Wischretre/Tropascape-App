using Tropascape.Data;

namespace Tropascape.Services;

/// <summary>
/// Converts data-layer failures into ServiceException, so WinForms never handles Tropascape.Data types.
/// </summary>
internal static class ServiceGuard
{
    public static async Task<T> RunAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (DataAccessException ex)
        {
            throw new ServiceException(ex.Message);
        }
    }
}
