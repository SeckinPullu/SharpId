namespace SharpId.Application.Abstractions.Security;

internal interface IFieldEncryptor
{
    string Encrypt(string plaintext, string context);
}
