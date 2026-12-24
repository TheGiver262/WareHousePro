using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace QuanLyHangHoa.Updates;

/// <summary>
/// tách kết quả chữ ký, chuỗi chứng chỉ, timestamp và danh tính publisher để báo đúng lỗi.
/// </summary>
public sealed record AuthenticodeVerificationResult(
    bool SignatureValid,
    bool ChainValid,
    bool TimestampValid,
    string Thumbprint);

/// <summary>
/// ranh giới kiểm tra chữ ký để UpdateService không phụ thuộc trực tiếp vào WinTrust.
/// </summary>
public interface IAuthenticodeVerifier
{
    AuthenticodeVerificationResult Verify(string filePath);
}

/// <summary>
/// dùng chính sách Authenticode của Windows và giữ state đủ lâu để đọc countersigner timestamp.
/// </summary>
public sealed class AuthenticodeVerifier : IAuthenticodeVerifier
{
    private static readonly Guid GenericVerifyV2 =
        new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    private const uint StateActionVerify = 1;
    private const uint StateActionClose = 2;

    public AuthenticodeVerificationResult Verify(string filePath)
    {
        // dùng chính chính sách Authenticode của Windows để kiểm tra chain và thu hồi.
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be empty.", nameof(filePath));
        }

        // WinTrust nhận cấu trúc native chứa đường dẫn; vùng nhớ này phải sống hết lần verify.
        var fileInfo = new WinTrustFileInfo(filePath);
        var fileInfoPointer = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPointer, fDeleteOld: false);
            var trustData = new WinTrustData(fileInfoPointer);
            try
            {
                var action = GenericVerifyV2;
                // giữ StateData đến lúc đọc countersigner, rồi đóng để WinTrust trả bộ nhớ.
                // cửa sổ giả -1 buộc kiểm tra im lặng, không hiện hộp thoại xác nhận cho người dùng.
                var trustStatus = WinVerifyTrust(new IntPtr(-1), ref action, ref trustData);
                var trusted = trustStatus == 0;
                var thumbprint = ReadSignerThumbprint(filePath);

                return new AuthenticodeVerificationResult(
                    SignatureValid: trusted,
                    ChainValid: trusted,
                    TimestampValid: trusted && HasTrustedTimestamp(trustData.StateData),
                    Thumbprint: thumbprint);
            }
            finally
            {
                if (trustData.StateData != IntPtr.Zero)
                {
                    // đóng state bằng chính API WinTrust trước khi giải phóng cấu trúc file bên ngoài.
                    trustData.StateAction = StateActionClose;
                    var action = GenericVerifyV2;
                    _ = WinVerifyTrust(new IntPtr(-1), ref action, ref trustData);
                }
            }
        }
        finally
        {
            // hủy phần marshal của cấu trúc rồi mới trả vùng nhớ HGlobal.
            Marshal.DestroyStructure<WinTrustFileInfo>(fileInfoPointer);
            Marshal.FreeHGlobal(fileInfoPointer);
        }
    }

    private static bool HasTrustedTimestamp(IntPtr stateData)
    {
        // timestamp phải có countersigner không lỗi và có certificate chain.
        // chỉ nhìn ngày ký của certificate chính chưa chứng minh timestamp tin cậy.
        if (stateData == IntPtr.Zero)
        {
            return false;
        }

        var providerData = WTHelperProvDataFromStateData(stateData);
        if (providerData == IntPtr.Zero)
        {
            return false;
        }

        var signerPointer = WTHelperGetProvSignerFromChain(
            providerData, signerIndex: 0, counterSigner: false, counterSignerIndex: 0);
        if (signerPointer == IntPtr.Zero)
        {
            return false;
        }

        // signer chính phải khai báo countersigner; countersigner đó mới là bằng chứng timestamp.
        var signer = Marshal.PtrToStructure<CryptProviderSigner>(signerPointer);
        var counterSignerPointer = WTHelperGetProvSignerFromChain(
            providerData, signerIndex: 0, counterSigner: true, counterSignerIndex: 0);
        if (signer.CounterSignerCount == 0 || counterSignerPointer == IntPtr.Zero)
        {
            return false;
        }

        var counterSigner = Marshal.PtrToStructure<CryptProviderSigner>(counterSignerPointer);
        return counterSigner.Error == 0 && counterSigner.CertificateChainCount > 0;
    }

    // thumbprint được đọc riêng để ghim publisher; lỗi đọc trả chuỗi rỗng và sẽ bị UpdateService từ chối.
    private static string ReadSignerThumbprint(string filePath)
    {
        try
        {
            // X509CertificateLoader loads certificate files, not Authenticode signers embedded
            // in PE files. Keep the Windows extraction API for the separately verified signature;
            // see dotnet/runtime#109941. The surrounding trust/timestamp and publisher-pin checks
            // are unchanged; extraction failure still returns an empty thumbprint (fail closed).
#pragma warning disable SYSLIB0057
            using var signerCertificate = X509Certificate.CreateFromSignedFile(filePath);
#pragma warning restore SYSLIB0057
            using var certificate = new X509Certificate2(signerCertificate);
            return certificate.Thumbprint ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int WinVerifyTrust(
        IntPtr windowHandle,
        [In] ref Guid actionId,
        [In] ref WinTrustData trustData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperProvDataFromStateData(IntPtr stateData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvSignerFromChain(
        IntPtr providerData,
        uint signerIndex,
        [MarshalAs(UnmanagedType.Bool)] bool counterSigner,
        uint counterSignerIndex);

    // các cấu trúc dưới đây phải giữ đúng thứ tự trường theo WinTrust ABI.
    [StructLayout(LayoutKind.Sequential)]
    private struct CryptProviderSigner
    {
        public uint StructureSize;
        public System.Runtime.InteropServices.ComTypes.FILETIME VerifyAsOf;
        public uint CertificateChainCount;
        public IntPtr CertificateChain;
        public uint SignerType;
        public IntPtr SignerInfo;
        public uint Error;
        public uint CounterSignerCount;
        public IntPtr CounterSigners;
        public IntPtr ChainContext;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class WinTrustFileInfo
    {
        public WinTrustFileInfo(string filePath)
        {
            StructureSize = (uint)Marshal.SizeOf<WinTrustFileInfo>();
            FilePath = filePath;
        }

        public uint StructureSize;
        public string FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public WinTrustData(IntPtr fileInfoPointer)
        {
            StructureSize = (uint)Marshal.SizeOf<WinTrustData>();
            PolicyCallbackData = IntPtr.Zero;
            SipClientData = IntPtr.Zero;
            UiChoice = 2;
            RevocationChecks = 1;
            UnionChoice = 1;
            FileInfoPointer = fileInfoPointer;
            StateAction = StateActionVerify;
            StateData = IntPtr.Zero;
            UrlReference = IntPtr.Zero;
            ProviderFlags = 0x00000040;
            UiContext = 0;
            SignatureSettings = IntPtr.Zero;
        }

        public uint StructureSize;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr FileInfoPointer;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }
}
