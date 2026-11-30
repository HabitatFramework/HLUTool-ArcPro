// HLUTool is used to view and maintain habitat and land use GIS data.
// Copyright © 2019 London & South East Record Centres (LaSER)
// Copyright © 2020 Greenspace Information for Greater London CIC
// Copyright © 2025-2026 Andy Foy Consulting
//
// This file is part of HLUTool.
//
// HLUTool is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// HLUTool is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with HLUTool.  If not, see <http://www.gnu.org/licenses/>.

using HLU.Data.Model;
using System;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Input;

namespace HLU.UI.ViewModel
{
    /// <summary>
    /// Contains the data and commands for the Bulk Update window.
    /// </summary>
    /// <param name="viewModelMain"></param>
    /// <param name="osmmBulkUpdateMode"></param>
    /// <param name="deleteOrphanBapHabitats"></param>
    /// <param name="deletePotentialBapHabitats"></param>
    /// <param name="deleteIHSCodes"></param>
    /// <param name="deleteSecondaryCodes"></param>
    /// <param name="sourceCount"></param>
    /// <param name="createHistory"></param>
    /// <param name="determinationQuality"></param>
    /// <param name="interpretationQuality"></param>
    /// <param name="primaryHabitatChanged"></param>
    internal class ViewModelWindowBulkUpdate(ViewModelWindowMain viewModelMain,
        bool osmmBulkUpdateMode,
        bool deleteOrphanBapHabitats,
        bool deletePotentialBapHabitats,
        bool deleteIHSCodes,
        bool deleteSecondaryCodes,
        int sourceCount,
        bool createHistory,
        string determinationQuality,
        string interpretationQuality,
        bool primaryHabitatChanged) : ViewModelBase, IDataErrorInfo
    {
        #region Fields

        private ViewModelWindowMain _viewModelMain = viewModelMain;

        private ICommand _okCommand;
        private ICommand _cancelCommand;
        private string _displayName = "Bulk Update";

        private bool _osmmBulkUpdateMode = osmmBulkUpdateMode;

        private bool _deleteOrphanBapHabitats = deleteOrphanBapHabitats;
        private bool _deletePotentialBapHabitats = deletePotentialBapHabitats;
        private bool _deleteIHSCodes = deleteIHSCodes && viewModelMain.IhsAvailable;
        private bool _deleteSecondaryCodes = deleteSecondaryCodes;
        private int _sourceCount = sourceCount;
        private bool _createHistory = createHistory;
        private string _determinationQuality = determinationQuality;
        private string _interpretationQuality = interpretationQuality;
        private bool _primaryHabitatChanged = primaryHabitatChanged;

        #endregion Fields

        #region ViewModelBase Members

        public override string DisplayName
        {
            get
            {
                return _displayName;
            }
            set
            {
                _displayName = value;
            }
        }

        public override string WindowTitle
        {
            get
            {
                return _displayName;
            }
        }

        #endregion ViewModelBase Members

        #region RequestClose

        // Declare the delegate since using non-generic pattern
        public delegate void RequestCloseEventHandler(bool apply,
            bool bulkDeleteOrphanBapHabitats,
            bool bulkDeletePotentialBapHabitats,
            bool bulkDeleteIHSCodes,
            bool bulkDeleteSecondaryCodes,
            bool bulkCreateHistory,
            string bulkDeterminationQuality,
            string bulkInterpretationQuality);

        // Declare the event
        public event RequestCloseEventHandler RequestClose;

        #endregion RequestClose

        #region Ok Command

        /// <summary>
        /// Gets the command for the Ok button
        /// </summary>
        /// <value>The command to execute when the Ok button is clicked.</value>
        public ICommand OkCommand
        {
            get
            {
                if (_okCommand == null)
                {
                    Action<object> okAction = new(this.OkCommandClick);
                    _okCommand = new RelayCommand(okAction, param => this.CanOk);
                }

                return _okCommand;
            }
        }

        /// <summary>
        /// Handles event when Ok button is clicked
        /// </summary>
        /// <param name="param">The parameter passed to the command.</param>
        private void OkCommandClick(object param)
        {
            RequestClose?.Invoke(true,
                _deleteOrphanBapHabitats,
                _deletePotentialBapHabitats,
                _deleteIHSCodes,
                _deleteSecondaryCodes,
                _createHistory,
                _determinationQuality,
                _interpretationQuality);
        }

        /// <summary>
        /// Gets a value indicating whether the Ok command can be executed.
        /// </summary>
        /// <value><c>true</c> if the Ok command can be executed; otherwise, <c>false</c>.</value>
        private bool CanOk
        {
            get
            {
                return true;
            }
        }

        #endregion Ok Command

        #region Cancel Command

        /// <summary>
        /// Gets the command for the Cancel button
        /// </summary>
        /// <value>The command to execute when the Cancel button is clicked.</value>
        public ICommand CancelCommand
        {
            get
            {
                if (_cancelCommand == null)
                {
                    Action<object> cancelAction = new(this.CancelCommandClick);
                    _cancelCommand = new RelayCommand(cancelAction);
                }
                return _cancelCommand;
            }
        }

        /// <summary>
        /// Handles event when Cancel button is clicked
        /// </summary>
        /// <param name="param">The parameter passed to the command.</param>
        private void CancelCommandClick(object param)
        {
            RequestClose?.Invoke(false, false, false, false, false, false, null, null);
        }

        #endregion Cancel Command

        #region Interface

        /// <summary>
        /// Gets or sets whether orphan bap habitats should be deleted.
        /// </summary>
        /// <value>
        ///   <c>true</c> if orphan bap habittas should be deleted; otherwise, <c>false</c>.
        /// </value>
        public bool DeleteOrphanBapHabitats
        {
            get
            {
                return _deleteOrphanBapHabitats;
            }
            set
            {
                _deleteOrphanBapHabitats = value;
            }
        }

        /// <summary>
        /// Gets or sets whether existing potential bap habitats should be deleted.
        /// </summary>
        /// <value>
        ///   <c>true</c> if existing potential bap habittas should be deleted; otherwise, <c>false</c>.
        /// </value>
        public bool DeletePotentialBapHabitats
        {
            get
            {
                return _deletePotentialBapHabitats;
            }
            set
            {
                _deletePotentialBapHabitats = value;
            }
        }

        /// <summary>
        /// Gets or sets whether existing IHS codes should be deleted.
        /// </summary>
        /// <value>
        ///   <c>true</c> if existing IHS codes should be deleted; otherwise, <c>false</c>.
        /// </value>
        public bool DeleteIHSCodes
        {
            get
            {
                return _deleteIHSCodes;
            }
            set
            {
                _deleteIHSCodes = value;
            }
        }

        /// <summary>
        /// Gets or sets whether existing secondary codes should be deleted.
        /// </summary>
        /// <value>
        ///   <c>True</c> if all existing secondary codes should be deleted; otherwise,
        /// <c>False</c> if no secondary codes should be deleted.
        /// </value>
        public bool DeleteSecondaryCodes
        {
            get
            {
                return _deleteSecondaryCodes;
            }
            set
            {
                _deleteSecondaryCodes = value;
            }
        }

        /// <summary>
        /// Gets or sets whether existing sources should be deleted.
        /// </summary>
        /// <value>
        ///   <c>true</c> if existing sources should be deleted; otherwise, <c>false</c>.
        /// </value>
        public bool DeleteSources
        {
            get
            {
                return (_sourceCount != 0);
            }
        }

        /// <summary>
        /// Gets or sets whether history records should be created.
        /// </summary>
        /// <value>
        ///   <c>true</c> if history records should be created; otherwise, <c>false</c>.
        /// </value>
        public bool CreateHistory
        {
            get
            {
                return _createHistory;
            }
            set
            {
                _createHistory = value;
            }
        }

        /// <summary>
        /// Gets the determination quality codes that can be applied to primary
        /// bap habitats.
        /// </summary>
        /// <value>
        /// The primary bap determination quality codes.
        /// </value>
        public HluDataSet.lut_quality_determinationRow[] BapDeterminationQualityCodes
        {
            get
            {
                return _viewModelMain.BapDeterminationQualityCodesAuto;
            }
        }

        /// <summary>
        /// Gets the Determination Quality to apply for new
        /// Bap Habitats in OSMM Bulk Update mode.
        /// </summary>
        /// <value>
        /// The Determination Quality to apply for OSMM Bulk Updates.
        /// </value>
        public string DeterminationQuality
        {
            get
            {
                return _determinationQuality;
            }
            set
            {
                _determinationQuality = value;
            }
        }

        /// <summary>
        /// Gets the interpretation quality codes that can be applied to primary
        /// bap habitats.
        /// </summary>
        /// <value>
        /// The primary bap interpretation quality codes.
        /// </value>
        public HluDataSet.lut_quality_interpretationRow[] InterpretationQualityCodes
        {
            get
            {
                return _viewModelMain.InterpretationQualityCodes;
            }
        }

        /// <summary>
        /// Gets the Interpretation Quality to apply for new
        /// Bap Habitats in OSMM Bulk Update mode.
        /// </summary>
        /// <value>
        /// The Interpretation Quality to apply for OSMM Bulk Updates.
        /// </value>
        public string InterpretationQuality
        {
            get
            {
                return _interpretationQuality;
            }
            set
            {
                _interpretationQuality = value;
            }
        }

        /// <summary>
        /// Hide control when in OSMM Bulk Update mode.
        /// </summary>
        public Visibility HideInOSMMBulkUpdateMode
        {
            get
            {
                // Hide the control if in OSMM Bulk Update mode
                if (_osmmBulkUpdateMode == true)
                    return Visibility.Hidden;
                else
                    return Visibility.Visible;
            }
            set
            {
            }
        }

        /// <summary>
        /// Show control when in OSMM Bulk Update mode.
        /// </summary>
        public Visibility ShowInOSMMBulkUpdateMode
        {
            get
            {
                // Show the control if in OSMM Bulk Update mode
                if (_osmmBulkUpdateMode == true)
                {
                    return Visibility.Visible;
                }
                else
                {
                    return Visibility.Collapsed;
                }
            }
            set
            {
            }
        }

        /// <summary>
        /// Enable control when in OSMM Bulk Update mode.
        /// </summary>
        public bool EnableInOSMMBulkUpdateMode
        {
            get
            {
                // Enable the control if in OSMM Bulk Update mode
                if (_osmmBulkUpdateMode == true)
                {
                    return true;
                }
                else
                {
                    return false;
                }
            }
            set
            {
            }
        }

        /// <summary>
        /// Disable control when in OSMM Bulk Update mode.
        /// </summary>
        public bool DisableInOSMMBulkUpdateMode
        {
            get
            {
                // Disable the control if in OSMM Bulk Update mode
                if (_osmmBulkUpdateMode == false)
                {
                    return true;
                }
                else
                {
                    return false;
                }
            }
            set
            {
            }
        }

        /// <summary>
        /// Enable control when the primary habitat has changed.
        /// </summary>
        public bool EnableDeleteOrphanBapHabitats
        {
            get
            {
                // Enable the control if the primary habitat has changed
                if (_primaryHabitatChanged == true)
                {
                    return true;
                }
                else
                {
                    return false;
                }
            }
            set
            {
            }
        }

        /// <summary>
        /// Enable control when the primary habitat has changed.
        /// </summary>
        public bool EnableDeletePotentialBapHabitats
        {
            get
            {
                // Enable the control if the primary habitat has changed
                if (_primaryHabitatChanged == true)
                {
                    return true;
                }
                else
                {
                    return false;
                }
            }
            set
            {
            }
        }

        /// <summary>
        /// Enable control when in not OSMM Bulk Update mode.
        /// </summary>
        public bool EnableDeleteIHSCodes
        {
            get
            {
                // Enable the control if not in OSMM Bulk Update mode and IHS tables exist
                if (_osmmBulkUpdateMode == false && _viewModelMain.IhsAvailable)
                {
                    return true;
                }
                else
                {
                    return false;
                }
            }
            set
            {
            }
        }

        /// <summary>
        /// Enable control when not in OSMM Bulk Update mode and
        /// the primary habitat has changed.
        /// </summary>
        public bool EnableDeleteSecondaryCodes
        {
            get
            {
                // Enable the control if not in OSMM Bulk Update mode and
                // the primary habitat has changed
                if ((_osmmBulkUpdateMode == false) && (_primaryHabitatChanged == true))
                {
                    return true;
                }
                else
                {
                    return false;
                }
            }
            set
            {
            }
        }

        #endregion Interface

        #region IDataErrorInfo Members

        public string Error
        {
            get
            {
                StringBuilder error = new();

                if (String.IsNullOrEmpty(DeterminationQuality))
                    error.Append(Environment.NewLine).Append("You must choose a Determination Quality");

                if (String.IsNullOrEmpty(InterpretationQuality))
                    error.Append(Environment.NewLine).Append("You must choose an Interpretation Quality");

                if (error.Length > 0)
                    return error.ToString();
                else
                    return null;
            }
        }

        public string this[string columnName]
        {
            get
            {
                string error = null;

                switch (columnName)
                {
                    case "DeterminationQuality":
                        if (String.IsNullOrEmpty(DeterminationQuality))
                            error = "Error: You must choose a Determination Quality";
                        break;

                    case "InterpretationQuality":
                        if (String.IsNullOrEmpty(InterpretationQuality))
                            error = "Error: You must choose an Interpretation Quality";
                        break;
                }

                CommandManager.InvalidateRequerySuggested();

                return error;
            }
        }

        #endregion IDataErrorInfo Members
    }
}