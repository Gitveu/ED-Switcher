using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using EDAccountSwitcher.Core;
using L = EDAccountSwitcher.Localization.LocalizationManager;

namespace EDAccountSwitcher
{
    public sealed partial class AddAccountPage : UserControl
    {
        private string _encCode = null;
        private FrontierAuth _auth;
        private string _activePlaceholderValue = null;

        public AddAccountPage()
        {
            InitializeComponent();

            string machineId = MachineId.GetId();
            _auth = new FrontierAuth(machineId);

            Loaded += (_, _) => UpdatePlaceholderVisibility();
            UpdatePlaceholderVisibility();
        }

        private void UpdatePlaceholderVisibility()
        {
            bool visible = SettingsStore.GetBool("PlaceholderUnlocked", false)
                && SettingsStore.GetBool("PlaceholderEnabled", false);
            PlaceholderPanel.IsVisible = visible;
        }

        private void PlaceholderBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is not TextBox box || string.IsNullOrEmpty(box.Text))
                return;

            var filtered = new System.Text.StringBuilder(MachineId.IdLength);
            foreach (char c in box.Text)
            {
                if (filtered.Length >= MachineId.IdLength)
                    break;

                if ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))
                    filtered.Append(char.ToLowerInvariant(c));
            }

            string clean = filtered.ToString();
            if (!string.Equals(box.Text, clean, StringComparison.Ordinal))
            {
                int caret = Math.Min(box.CaretIndex, clean.Length);
                box.Text = clean;
                box.CaretIndex = caret;
            }
        }

        private string GetInstallPath() =>
            SettingsStore.GetString("EdInstallPath",
                @"C:\Program Files (x86)\Steam\steamapps\common\Elite Dangerous");

        private async void AuthButton_Click(object sender, RoutedEventArgs e)
        {
            ErrorText.IsVisible = false;
            LoadingRing.IsVisible = true;
            AuthButton.IsEnabled = false;

            try
            {
                string profile = (ProfileBox.Text ?? string.Empty).Trim();
                string email = (EmailBox.Text ?? string.Empty).Trim();
                string password = PasswordBox.Text ?? string.Empty;

                if (string.IsNullOrEmpty(profile) || string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
                {
                    ShowMessage(L.Get("AddAccount_FillAllFields"));
                    return;
                }

                if (_encCode != null && TwoFactorPanel.IsVisible)
                {
                    string code = (TwoFactorBox.Text ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(code))
                    {
                        ShowMessage(L.Get("AddAccount_EnterCode"));
                        return;
                    }

                    var tfResult = await _auth.SubmitTwoFactorAsync(_encCode, code);
                    if (tfResult is TwoFactorResult.Success tfSuccess)
                    {
                        SaveAccount(profile, email, password, tfSuccess.MachineToken);
                    }
                    else if (tfResult is TwoFactorResult.Error tfErr)
                    {
                        ShowMessage(L.Format("AddAccount_TwoFactorError", tfErr.Message));
                    }
                }
                else
                {
                    string customVal = PlaceholderPanel.IsVisible
                        ? (PlaceholderBox.Text ?? string.Empty).Trim().ToLowerInvariant()
                        : string.Empty;

                    if (!string.IsNullOrEmpty(customVal) && !MachineId.IsValidId(customVal))
                    {
                        ShowMessage("placeholder");
                        return;
                    }

                    _activePlaceholderValue = string.IsNullOrEmpty(customVal) ? null : customVal;

                    string effectiveId = _activePlaceholderValue ?? MachineId.GetId();
                    _auth?.Dispose();
                    _auth = new FrontierAuth(effectiveId);

                    var signResult = await _auth.SignInAsync(email, password);

                    if (signResult is SignInResult.Success success)
                    {
                        SaveAccount(profile, email, password, success.MachineToken);
                    }
                    else if (signResult is SignInResult.RequiresTwoFactor req2fa)
                    {
                        _encCode = req2fa.EncCode;
                        TwoFactorPanel.IsVisible = true;
                        AuthButton.Content = L.Get("AddAccount_SubmitCode");
                    }
                    else if (signResult is SignInResult.Error err)
                    {
                        ShowMessage(L.Format("AddAccount_LoginError", err.Message));
                    }
                }
            }
            catch (Exception ex)
            {
                ShowMessage(L.Format("AddAccount_UnexpectedError", ex.Message));
            }
            finally
            {
                LoadingRing.IsVisible = false;
                AuthButton.IsEnabled = true;
            }
        }

        private void SaveAccount(string profile, string email, string password, string machineToken)
        {
            try
            {
                string installPath = GetInstallPath();
                var credStore = CredStore.FromEdInstallDir(installPath);
                string credPath = credStore.CredPathForProfile(profile);

                credStore.SaveCredentials(credPath, email, credStore.Encrypt(password), machineToken);

                string tagKey = $"ProfileTag_{profile.ToLowerInvariant()}";
                SettingsStore.Set(tagKey, _activePlaceholderValue ?? string.Empty);

                ProfileBox.Text = "";
                EmailBox.Text = "";
                PasswordBox.Text = "";
                PlaceholderBox.Text = "";
                TwoFactorBox.Text = "";
                TwoFactorPanel.IsVisible = false;
                AuthButton.Content = L.Get("AddAccount_AuthButton");
                _encCode = null;
                _activePlaceholderValue = null;

                _auth.Dispose();
                _auth = new FrontierAuth(MachineId.GetId());

                ShowMessage(L.Get("AddAccount_Saved"), isSuccess: true);
            }
            catch (Exception ex)
            {
                ShowMessage(L.Format("AddAccount_SaveFailed", ex.Message));
            }
        }

        /// Shows a status line under the title. The colour is set every time, so an
        /// error after a successful save is no longer painted green.
        private void ShowMessage(string message, bool isSuccess = false)
        {
            ErrorText.Foreground = new SolidColorBrush(isSuccess
                ? Colors.LightGreen
                : Colors.OrangeRed);

            ErrorText.Text = message;
            ErrorText.IsVisible = true;
        }
    }
}
