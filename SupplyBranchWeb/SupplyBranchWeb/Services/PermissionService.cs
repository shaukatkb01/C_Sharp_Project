using SupplyBranchWeb.DataAccess;

namespace SupplyBranchWeb.Services
{
    /// <summary>
    /// Mirrors the desktop permission model:
    /// the "admin" user sees everything, other users only see modules
    /// granted in dbo.UserModuleAccess.
    /// </summary>
    public class PermissionService
    {
        private readonly ICurrentUserService _currentUser;
        private readonly ModuleDAL _moduleDal;

        private HashSet<string>? _codes;

        public PermissionService(ICurrentUserService currentUser, ModuleDAL moduleDal)
        {
            _currentUser = currentUser;
            _moduleDal = moduleDal;
        }

        public bool IsAdmin =>
            string.Equals(_currentUser.UserName, "admin", StringComparison.OrdinalIgnoreCase);

        public bool IsAuthenticated => _currentUser.IsAuthenticated;

        public HashSet<string> AllowedCodes
        {
            get
            {
                if (_codes == null)
                {
                    _codes = IsAdmin
                        ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                        : _moduleDal.GetAllowedModuleCodes(_currentUser.UserId);
                }

                return _codes;
            }
        }

        public bool Can(string? moduleCode)
        {
            if (!_currentUser.IsAuthenticated)
                return false;

            if (IsAdmin)
                return true;

            if (string.IsNullOrWhiteSpace(moduleCode))
                return true;

            return AllowedCodes.Contains(moduleCode.Trim());
        }

        public bool CanAny(params string[] moduleCodes)
        {
            if (IsAdmin) return true;
            return moduleCodes.Any(Can);
        }
    }
}
