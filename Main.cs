/*
 * MangoWriter
 * Copyright (c) Tomasello Software
 * SPDX-License-Identifier: MIT
 */

namespace MangoWriter
{
    public partial class MainForm
    {
        private static bool _cliArgs;

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            _cliArgs = args.Length > 0 && !args[0].StartsWith("#", StringComparison.Ordinal);
            var form = new MainForm();

            if (_cliArgs)
            {
                form.Shown += (sender, e) =>
                    form.BeginInvoke(new Action(() => form.CLIOpen(args)));
            }

            Application.Run(form);
        }
    }
}
