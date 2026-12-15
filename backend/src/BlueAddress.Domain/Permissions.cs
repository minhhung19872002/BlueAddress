namespace BlueAddress.Domain;

/// <summary>QT-05: permission catalog (seeded). Codes are referenced by [HasPermission] on API endpoints.</summary>
public static class Perms
{
    public const string UsersView = "system.users.view", UsersManage = "system.users.manage", RolesManage = "system.roles.manage",
        DepartmentsManage = "system.departments.manage", SettingsManage = "system.settings.manage", AuditView = "system.audit.view",
        BackupManage = "system.backup.manage", MonitorView = "system.monitor.view", ApiClientsManage = "system.api_clients.manage";

    public const string AdminUnitsManage = "catalog.adminunits.manage", StreetsView = "catalog.streets.view", StreetsManage = "catalog.streets.manage",
        StreetsEditGeometry = "catalog.streets.edit_geometry", ListsManage = "catalog.lists.manage", CatalogImport = "catalog.import";

    public const string HouseView = "house.view", HouseCreate = "house.create", HouseUpdate = "house.update", HouseDelete = "house.delete",
        HouseEditNumberAfterLock = "house.edit_number_after_lock", HouseViewPii = "house.view_pii", HousePhotoAdd = "house.photo.add",
        HousePhotoDelete = "house.photo.delete", HouseLocationEdit = "house.location.edit", HouseExport = "house.export",
        HouseQrPrint = "house.qr.print", HouseMarkResurvey = "house.mark_resurvey", ReviewCheck = "house.review.check",
        ReviewApprove = "house.review.approve", ReviewSign = "house.review.sign", ReviewReject = "house.review.reject";

    public const string PlanView = "plan.view", PlanManage = "plan.manage", PlanSubmit = "plan.submit", PlanApprove = "plan.approve";
    public const string PlateView = "plate.view", PlateIssue = "plate.issue", PlateConfirmInstall = "plate.confirm_install", PlateRevoke = "plate.revoke";
    public const string SurveyCampaignManage = "survey.campaign.manage", SurveyTaskAssign = "survey.task.assign", SurveyTaskExecute = "survey.task.execute",
        SurveyAccept = "survey.accept", InstallCampaignManage = "install.campaign.manage", InstallTaskExecute = "install.task.execute", InstallAccept = "install.accept";
    public const string DossierReceive = "dossier.receive", DossierAssign = "dossier.assign", DossierProcess = "dossier.process",
        DossierApprove = "dossier.approve", DossierSign = "dossier.sign", DossierReopen = "dossier.reopen";
    public const string ReportView = "report.view", ReportExport = "report.export", DashboardView = "dashboard.view";
    public const string FeedbackHandle = "feedback.handle";

    public static readonly (string Code, string Name, string Group)[] All =
    [
        (UsersView, "Xem người dùng", "Hệ thống"), (UsersManage, "Quản lý người dùng", "Hệ thống"), (RolesManage, "Quản lý vai trò, phân quyền", "Hệ thống"),
        (DepartmentsManage, "Quản lý phòng ban", "Hệ thống"), (SettingsManage, "Cấu hình hệ thống", "Hệ thống"), (AuditView, "Xem nhật ký hệ thống", "Hệ thống"),
        (BackupManage, "Sao lưu, phục hồi", "Hệ thống"), (MonitorView, "Giám sát hệ thống", "Hệ thống"), (ApiClientsManage, "Quản lý khóa API tích hợp", "Hệ thống"),
        (AdminUnitsManage, "Quản lý đơn vị hành chính", "Danh mục"), (StreetsView, "Xem tuyến đường", "Danh mục"), (StreetsManage, "Quản lý tuyến đường", "Danh mục"),
        (StreetsEditGeometry, "Số hóa hình học tuyến", "Danh mục"), (ListsManage, "Quản lý danh mục dùng chung", "Danh mục"), (CatalogImport, "Nhập dữ liệu", "Danh mục"),
        (HouseView, "Xem hồ sơ số nhà", "Hồ sơ số nhà"), (HouseCreate, "Tạo hồ sơ", "Hồ sơ số nhà"), (HouseUpdate, "Cập nhật hồ sơ", "Hồ sơ số nhà"),
        (HouseDelete, "Xóa hồ sơ", "Hồ sơ số nhà"), (HouseEditNumberAfterLock, "Sửa số nhà sau thời hạn khóa", "Hồ sơ số nhà"),
        (HouseViewPii, "Xem CCCD/SĐT đầy đủ", "Hồ sơ số nhà"), (HousePhotoAdd, "Thêm ảnh", "Hồ sơ số nhà"), (HousePhotoDelete, "Xóa ảnh", "Hồ sơ số nhà"),
        (HouseLocationEdit, "Hiệu chỉnh vị trí", "Hồ sơ số nhà"), (HouseExport, "Xuất dữ liệu hồ sơ", "Hồ sơ số nhà"), (HouseQrPrint, "In tem QR", "Hồ sơ số nhà"),
        (HouseMarkResurvey, "Đánh dấu khảo sát lại", "Hồ sơ số nhà"), (ReviewCheck, "Kiểm tra hồ sơ", "Hồ sơ số nhà"), (ReviewApprove, "Phê duyệt hồ sơ", "Hồ sơ số nhà"),
        (ReviewSign, "Ký duyệt hồ sơ", "Hồ sơ số nhà"), (ReviewReject, "Từ chối / trả lại hồ sơ", "Hồ sơ số nhà"),
        (PlanView, "Xem phương án", "Phương án đánh số"), (PlanManage, "Lập phương án", "Phương án đánh số"), (PlanSubmit, "Trình duyệt phương án", "Phương án đánh số"),
        (PlanApprove, "Phê duyệt phương án", "Phương án đánh số"),
        (PlateView, "Xem biển số", "Biển số"), (PlateIssue, "Cấp biển số", "Biển số"), (PlateConfirmInstall, "Xác nhận gắn biển", "Biển số"), (PlateRevoke, "Thu hồi biển", "Biển số"),
        (SurveyCampaignManage, "Quản lý đợt khảo sát", "Khảo sát / thi công"), (SurveyTaskAssign, "Giao nhiệm vụ", "Khảo sát / thi công"),
        (SurveyTaskExecute, "Thực hiện khảo sát", "Khảo sát / thi công"), (SurveyAccept, "Nghiệm thu khảo sát", "Khảo sát / thi công"),
        (InstallCampaignManage, "Quản lý đợt thi công", "Khảo sát / thi công"), (InstallTaskExecute, "Thực hiện gắn biển", "Khảo sát / thi công"),
        (InstallAccept, "Nghiệm thu thi công", "Khảo sát / thi công"),
        (DossierReceive, "Tiếp nhận hồ sơ", "Hồ sơ hành chính"), (DossierAssign, "Phân công xử lý", "Hồ sơ hành chính"), (DossierProcess, "Xử lý hồ sơ", "Hồ sơ hành chính"),
        (DossierApprove, "Duyệt hồ sơ", "Hồ sơ hành chính"), (DossierSign, "Ký giấy chứng nhận", "Hồ sơ hành chính"), (DossierReopen, "Mở lại hồ sơ", "Hồ sơ hành chính"),
        (ReportView, "Xem báo cáo", "Báo cáo"), (ReportExport, "Xuất báo cáo", "Báo cáo"), (DashboardView, "Xem bảng điều khiển", "Báo cáo"),
        (FeedbackHandle, "Xử lý phản ánh người dân", "Phản ánh"),
    ];

    /// <summary>Default seeded roles (cannot be deleted).</summary>
    public static readonly Dictionary<string, (string Name, string[] Perms)> DefaultRoles = new()
    {
        ["admin"] = ("Quản trị viên", All.Select(p => p.Code).ToArray()),
        ["leader"] = ("Lãnh đạo", [UsersView, AuditView, StreetsView, HouseView, HouseViewPii, HouseExport, ReviewCheck, ReviewApprove, ReviewSign, ReviewReject,
            HouseMarkResurvey, PlanView, PlanApprove, PlateView, SurveyAccept, InstallAccept, DossierApprove, DossierSign, DossierReopen, DossierAssign,
            ReportView, ReportExport, DashboardView, MonitorView]),
        ["cadastral"] = ("Cán bộ địa chính", [UsersView, StreetsView, StreetsManage, StreetsEditGeometry, ListsManage, CatalogImport, AdminUnitsManage,
            HouseView, HouseCreate, HouseUpdate, HouseDelete, HouseViewPii, HousePhotoAdd, HousePhotoDelete, HouseLocationEdit, HouseExport, HouseQrPrint,
            HouseMarkResurvey, ReviewCheck, ReviewReject, PlanView, PlanManage, PlanSubmit, PlateView, PlateIssue, PlateConfirmInstall, PlateRevoke,
            SurveyCampaignManage, SurveyTaskAssign, SurveyAccept, InstallCampaignManage, InstallAccept, DossierReceive, DossierAssign, DossierProcess,
            ReportView, ReportExport, DashboardView, FeedbackHandle]),
        ["checker"] = ("Cán bộ kiểm tra", [StreetsView, HouseView, HouseExport, HouseMarkResurvey, ReviewCheck, ReviewReject, PlanView, PlateView,
            SurveyAccept, InstallAccept, DossierProcess, ReportView, DashboardView]),
        ["surveyor"] = ("Cán bộ khảo sát", [StreetsView, HouseView, HouseCreate, HouseUpdate, HousePhotoAdd, HouseLocationEdit, SurveyTaskExecute, PlateView]),
        ["installer"] = ("Cán bộ thi công", [StreetsView, HouseView, HousePhotoAdd, PlateView, PlateConfirmInstall, InstallTaskExecute]),
    };
}
