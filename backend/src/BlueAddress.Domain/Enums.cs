namespace BlueAddress.Domain;

// Enum values are stored as strings (English identifiers). Vietnamese labels live in EnumLabels.

public enum AdminLevel { Province, Commune, Hamlet }
public enum AccountLevel { System, Commune, Hamlet }
public enum StreetType { Duong, Pho, Hem, Ngo, Ngach, Kiet }
public enum Side { Left, Right }
public enum Parity { Odd, Even }
public enum StatusGroup { HouseNumber, Survey, Plate, Dossier }
public enum NumberType { Main, Sub }
public enum PositionType { Frontage, Alley }
public enum NumberStatus { HasNumber, NoNumber, PlannedNew, PlannedChange }
public enum LocationSource { Gps, Map, Manual }
public enum ReviewStage { Proposed, Checked, Approved, Signed, Rejected }
public enum RecordSource { InitialImport, Created, Survey }
public enum AddressChangeType { New, Change, Reissue, Adjust, AdminReorg }
public enum PhotoType { Facade, Plate, Current }
public enum PlanScope { Whole, Segment }
public enum NumberingMethod { Sequential, Distance }
public enum PlanStatus { Draft, Pending, Approved, Rejected }
public enum PlateIssueType { New, Change, Reissue }
public enum PlateStatus { Issued, Installed, NotInstalled, Revoked }
public enum StreetSignStatus { Installed, NotInstalled, Damaged }
public enum CampaignType { Survey, Install }
public enum CampaignStatus { Planned, Running, Closed }
public enum FieldTaskStatus { Assigned, InProgress, Submitted, Completed, Redo }
public enum TaskHouseResult { Pending, Passed, Resurvey }
public enum DossierRequestType { NewNumber, AdjustNumber, Reissue, Confirm }
public enum DossierChannel { Direct, Portal, PublicService }
public enum DossierStep { Receive, Assign, Appraise, Survey, ApproveNumber, IssuePlate, Return, Rejected }
public enum DossierStatus { Processing, Completed, Rejected }
public enum FeedbackType { WrongNumber, WrongLocation, WrongStreetName, DamagedPlate, NumberRequest, Other }
public enum FeedbackStatus { New, Processing, Resolved, Rejected }
public enum WarningType { Duplicate, WrongParity, WrongOrder, SubWithoutMain, FarFromStreet }
public enum WarningStatus { New, Processing, Resolved, Ignored }
public enum SubSuffixStyle { Letter, Slash }

public static class EnumLabels
{
    public static readonly Dictionary<string, Dictionary<string, string>> All = new()
    {
        [nameof(AdminLevel)] = new() { ["Province"] = "Tỉnh/Thành phố", ["Commune"] = "Xã/Phường", ["Hamlet"] = "Ấp/Thôn/Khu phố" },
        [nameof(AccountLevel)] = new() { ["System"] = "Hệ thống", ["Commune"] = "Xã/Phường", ["Hamlet"] = "Ấp/Thôn/Khu phố" },
        [nameof(StreetType)] = new() { ["Duong"] = "Đường", ["Pho"] = "Phố", ["Hem"] = "Hẻm", ["Ngo"] = "Ngõ", ["Ngach"] = "Ngách", ["Kiet"] = "Kiệt" },
        [nameof(Side)] = new() { ["Left"] = "Bên trái", ["Right"] = "Bên phải" },
        [nameof(Parity)] = new() { ["Odd"] = "Lẻ", ["Even"] = "Chẵn" },
        [nameof(NumberType)] = new() { ["Main"] = "Chính", ["Sub"] = "Phụ" },
        [nameof(PositionType)] = new() { ["Frontage"] = "Mặt đường", ["Alley"] = "Trong hẻm" },
        [nameof(NumberStatus)] = new() { ["HasNumber"] = "Đã có số", ["NoNumber"] = "Chưa có số", ["PlannedNew"] = "Dự kiến cấp mới", ["PlannedChange"] = "Dự kiến cấp đổi" },
        [nameof(LocationSource)] = new() { ["Gps"] = "GPS", ["Map"] = "Bản đồ", ["Manual"] = "Nhập liệu" },
        [nameof(ReviewStage)] = new() { ["Proposed"] = "Đề xuất", ["Checked"] = "Đã kiểm tra", ["Approved"] = "Đã duyệt", ["Signed"] = "Đã ký duyệt", ["Rejected"] = "Từ chối" },
        [nameof(RecordSource)] = new() { ["InitialImport"] = "Nhập ban đầu", ["Created"] = "Tạo mới", ["Survey"] = "Khảo sát" },
        [nameof(AddressChangeType)] = new() { ["New"] = "Cấp mới", ["Change"] = "Cấp đổi", ["Reissue"] = "Cấp lại", ["Adjust"] = "Điều chỉnh", ["AdminReorg"] = "Sắp xếp ĐVHC" },
        [nameof(PhotoType)] = new() { ["Facade"] = "Mặt tiền", ["Plate"] = "Biển số", ["Current"] = "Hiện trạng" },
        [nameof(NumberingMethod)] = new() { ["Sequential"] = "Tuần tự", ["Distance"] = "Theo khoảng cách" },
        [nameof(PlanStatus)] = new() { ["Draft"] = "Nháp", ["Pending"] = "Chờ duyệt", ["Approved"] = "Đã duyệt", ["Rejected"] = "Bị từ chối" },
        [nameof(PlateIssueType)] = new() { ["New"] = "Cấp mới", ["Change"] = "Cấp đổi", ["Reissue"] = "Cấp lại" },
        [nameof(PlateStatus)] = new() { ["Issued"] = "Đã cấp", ["Installed"] = "Đã gắn", ["NotInstalled"] = "Chưa gắn được", ["Revoked"] = "Đã thu hồi" },
        [nameof(StreetSignStatus)] = new() { ["Installed"] = "Đã gắn", ["NotInstalled"] = "Chưa gắn", ["Damaged"] = "Hư hỏng" },
        [nameof(CampaignType)] = new() { ["Survey"] = "Khảo sát", ["Install"] = "Thi công" },
        [nameof(CampaignStatus)] = new() { ["Planned"] = "Kế hoạch", ["Running"] = "Đang triển khai", ["Closed"] = "Đã kết thúc" },
        [nameof(FieldTaskStatus)] = new() { ["Assigned"] = "Được giao", ["InProgress"] = "Đang thực hiện", ["Submitted"] = "Đã gửi", ["Completed"] = "Hoàn thành", ["Redo"] = "Cần làm lại" },
        [nameof(TaskHouseResult)] = new() { ["Pending"] = "Chờ nghiệm thu", ["Passed"] = "Đạt", ["Resurvey"] = "Khảo sát lại" },
        [nameof(DossierRequestType)] = new() { ["NewNumber"] = "Cấp số nhà mới", ["AdjustNumber"] = "Điều chỉnh số nhà", ["Reissue"] = "Cấp lại", ["Confirm"] = "Xác nhận số nhà" },
        [nameof(DossierChannel)] = new() { ["Direct"] = "Trực tiếp", ["Portal"] = "Cổng tra cứu", ["PublicService"] = "Dịch vụ công" },
        [nameof(DossierStep)] = new() { ["Receive"] = "Tiếp nhận", ["Assign"] = "Phân công", ["Appraise"] = "Thẩm định", ["Survey"] = "Khảo sát", ["ApproveNumber"] = "Duyệt/Cấp số", ["IssuePlate"] = "Cấp biển", ["Return"] = "Trả kết quả", ["Rejected"] = "Từ chối" },
        [nameof(DossierStatus)] = new() { ["Processing"] = "Đang xử lý", ["Completed"] = "Hoàn thành", ["Rejected"] = "Từ chối" },
        [nameof(FeedbackType)] = new() { ["WrongNumber"] = "Sai số nhà", ["WrongLocation"] = "Sai vị trí", ["WrongStreetName"] = "Sai tên đường", ["DamagedPlate"] = "Biển hư hỏng", ["NumberRequest"] = "Đề nghị cấp số", ["Other"] = "Khác" },
        [nameof(FeedbackStatus)] = new() { ["New"] = "Mới", ["Processing"] = "Đang xử lý", ["Resolved"] = "Đã xử lý", ["Rejected"] = "Không chấp nhận" },
        [nameof(WarningType)] = new() { ["Duplicate"] = "Trùng số", ["WrongParity"] = "Sai chẵn/lẻ", ["WrongOrder"] = "Sai thứ tự trên tuyến", ["SubWithoutMain"] = "Số phụ không có số chính", ["FarFromStreet"] = "Nhà xa tuyến > 100 m" },
        [nameof(WarningStatus)] = new() { ["New"] = "Mới", ["Processing"] = "Đang xử lý", ["Resolved"] = "Đã xử lý", ["Ignored"] = "Bỏ qua" },
    };

    public static string Label<T>(T value) where T : struct, Enum
        => All.TryGetValue(typeof(T).Name, out var d) && d.TryGetValue(value.ToString(), out var s) ? s : value.ToString();
}
