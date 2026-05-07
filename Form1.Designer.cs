using System;
using System.Drawing;
using System.Windows.Forms;

namespace Agente // <-- DEBE COINCIDIR EXACTAMENTE CON TU PROYECTO (Si tu proyecto se llama Agente)
{
    partial class Form1 : System.Windows.Forms.Form
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Código generado por el Diseñador de Windows Forms

        private void InitializeComponent()
        {
            this.SuspendLayout();
            // 
            // Form1
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(8F, 20F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(950, 680);
            this.Name = "Form1";
            this.Text = "Soporte Corporativo";
            this.ResumeLayout(false);
        }

        #endregion
    }
}