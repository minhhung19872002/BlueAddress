namespace BlueAddress.Api.Infrastructure;

/// <summary>§17.3 hardening: refuse to start outside Development/Testing with missing or development secrets.</summary>
public static class SecurityGuard
{
    public static void ValidateSecrets(IHostEnvironment env, IConfiguration cfg)
    {
        if (env.IsDevelopment() || env.IsEnvironment("Testing")) return;
        var problems = new List<string>();
        Check(cfg["Jwt:SigningKey"], "Jwt__SigningKey", problems);
        Check(cfg["Security:PiiKey"], "Security__PiiKey", problems);
        if (problems.Count > 0)
            throw new InvalidOperationException("Cấu hình bảo mật chưa đạt, không khởi động: " + string.Join("; ", problems)
                + ". Đặt biến môi trường (xem .env.example), mỗi khóa ≥ 32 ký tự ngẫu nhiên.");
    }

    private static void Check(string? value, string name, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length < 32) problems.Add($"{name} thiếu hoặc ngắn hơn 32 ký tự");
        else if (value.Contains("dev-", StringComparison.OrdinalIgnoreCase) || value.Contains("change", StringComparison.OrdinalIgnoreCase)) problems.Add($"{name} đang dùng giá trị mẫu");
    }
}
