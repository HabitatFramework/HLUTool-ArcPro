// HLUTool is used to view and maintain habitat and land use GIS data.
// Copyright © 2011 Hampshire Biodiversity Information Centre
// Copyright © 2014 Sussex Biodiversity Record Centre
// Copyright © 2019 London & South East Record Centres (LaSER)
// Copyright © 2019-2022 Greenspace Information for Greater London CIC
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

using HLU.Data;
using HLU.Data.Connection;
using HLU.Data.Model;
using HLU.Date;
using HLU.Enums;
using HLU.Helpers;
using HLU.Properties;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using MessageBox = ArcGIS.Desktop.Framework.Dialogs.MessageBox;

namespace HLU.UI.ViewModel
{
    /// <summary>
    /// Database operations partial for ViewModelWindowMain.
    /// Contains: All database transactions, queries, table adapter operations, data persistence.
    /// </summary>
    internal partial class ViewModelWindowMain
    {
        #region Fields

        #region Fields - Database

        private DbBase _db;
        private Dictionary<Type, List<SqlFilterCondition>> _childRowFilterDict;
        private Dictionary<Type, string> _childRowOrderByDict;

        #endregion Fields - Database

        #region Fields - Selection Filters

        private DataTable _gisSelection;
        private List<List<SqlFilterCondition>> _incidSelectionWhereClause;
        private string _osmmUpdateWhereClause;
        private SqlFilterCondition _incidMMShadowIncidFilter;

        // Tracks whether the cached 'any OSMM updates' result needs to be re-queried.
        private bool _osmmUpdatesCheckDirty = true;

        private string _osmmUpdatesCheckedSiteID;

        #endregion Fields - Selection Filters

        #region Fields - Validation Lists

        private List<string> _habitatWarnings = [];
        private List<string> _priorityWarnings = [];
        private List<string> _detailsWarnings = [];
        private List<string[]> _conditionWarnings = null;
        private List<string[]> _source1Warnings = null;
        private List<string[]> _source2Warnings = null;
        private List<string[]> _source3Warnings = null;
        private List<string> _habitatErrors = [];
        private List<string> _priorityErrors = [];
        private List<string> _detailsErrors = [];
        private List<string[]> _conditionErrors = null;
        private List<string[]> _source1Errors = null;
        private List<string[]> _source2Errors = null;
        private List<string[]> _source3Errors = null;

        #endregion Fields - Validation Lists

        #endregion Fields

        #region Properties

        #region Properties - Selection State

        /// <summary>
        /// Gets or sets the DataTable representing the current selection in GIS for the toid table.
        /// This DataTable is used to determine which records in the database correspond to the
        /// features currently selected in GIS. It is built based on the current selection in GIS
        /// and is used to filter database queries to only include records that correspond to the
        /// selected features in GIS.
        /// </summary>
        /// <value>The DataTable representing the current selection in GIS for the toid table.</value>
        internal DataTable GisSelection
        {
            get
            {
                return _gisSelection;
            }
            set
            {
                _gisSelection = value;
            }
        }

        /// <summary>
        /// Gets or sets the DataTable representing the current selection in GIS for the incid table.
        /// This DataTable is used to determine which records in the database correspond to the
        /// features currently selected in GIS. It is built based on the current selection in GIS
        /// and is used to filter database queries to only include records that correspond to the
        /// selected features in GIS.
        /// </summary>
        /// <value>The DataTable representing the current selection in GIS for the incid table.</value>
        internal DataTable IncidSelection
        {
            get
            {
                return _incidSelection;
            }
            set
            {
                _incidSelection = value;
            }
        }

        /// <summary>
        /// Gets or sets the where clause conditions for the current selection in GIS, organized
        /// by table type. This is built based on the current selection in GIS and is used to
        /// filter database queries to only include records that correspond to the selected
        /// features in GIS. Each entry in the list corresponds to a set of conditions for a
        /// specific table type, allowing for complex filtering based on multiple related tables.
        /// </summary>
        /// <value>The where clause conditions for the current selection in GIS, organized by table type.</value>
        internal List<List<SqlFilterCondition>> IncidSelectionWhereClause
        {
            get
            {
                return _incidSelectionWhereClause;
            }
            set
            {
                _incidSelectionWhereClause = value;
            }
        }

        /// <summary>
        /// Gets or sets the where clause used to filter the osmm_updates table for updates
        /// to be applied in Bulk Update mode. This is built based on the current selection
        /// in GIS and is used to determine which records in the osmm_updates table should be
        /// updated when applying changes in Bulk Update mode.
        /// </summary>
        /// <value>The where clause used to filter the osmm_updates table for bulk updates.</value>
        internal string OSMMUpdateWhereClause
        {
            get
            {
                return _osmmUpdateWhereClause;
            }
            set
            {
                _osmmUpdateWhereClause = value;
            }
        }

        #endregion Properties - Selection State

        #region Properties - Filter State

        /// <summary>
        /// Are there any filters applied to the Incid table and
        /// is the tool currently not in Bulk Update mode?
        /// </summary>
        /// <returns><c>true</c> if there are filters applied and the tool is not in Bulk Update mode; otherwise, <c>false</c>.</returns>
        public bool IsFiltered
        {
            get
            {
                return (IsNotBulkMode || (IsBulkMode && IsOsmmBulkMode))
                    && _incidSelection != null
                    && _incidSelection.Rows.Count > 0;
            }
        }

        #endregion Properties - Filter State

        #region Properties - Validation

        internal List<string> HabitatWarnings
        {
            get
            {
                return _habitatWarnings;
            }
            set
            {
                _habitatWarnings = value;
            }
        }

        internal List<string> PriorityWarnings
        {
            get
            {
                return _priorityWarnings;
            }
            set
            {
                _priorityWarnings = value;
            }
        }

        internal List<string[]> ConditionWarnings
        {
            get
            {
                return _conditionWarnings;
            }
            set
            {
                _conditionWarnings = value;
            }
        }

        internal List<string> DetailsWarnings
        {
            get
            {
                return _detailsWarnings;
            }
            set
            {
                _detailsWarnings = value;
            }
        }

        internal List<string[]> Source1Warnings
        {
            get
            {
                return _source1Warnings;
            }
            set
            {
                _source1Warnings = value;
            }
        }

        internal List<string[]> Source2Warnings
        {
            get
            {
                return _source2Warnings;
            }
            set
            {
                _source2Warnings = value;
            }
        }

        internal List<string[]> Source3Warnings
        {
            get
            {
                return _source3Warnings;
            }
            set
            {
                _source3Warnings = value;
            }
        }

        internal List<string> HabitatErrors
        {
            get
            {
                return _habitatErrors;
            }
            set
            {
                _habitatErrors = value;
            }
        }

        internal List<string> PriorityErrors
        {
            get
            {
                return _priorityErrors;
            }
            set
            {
                _priorityErrors = value;
            }
        }

        internal List<string[]> ConditionErrors
        {
            get
            {
                return _conditionErrors;
            }
            set
            {
                _conditionErrors = value;
            }
        }

        internal List<string> DetailsErrors
        {
            get
            {
                return _detailsErrors;
            }
            set
            {
                _detailsErrors = value;
            }
        }

        internal List<string[]> Source1Errors
        {
            get
            {
                return _source1Errors;
            }
            set
            {
                _source1Errors = value;
            }
        }

        internal List<string[]> Source2Errors
        {
            get
            {
                return _source2Errors;
            }
            set
            {
                _source2Errors = value;
            }
        }

        internal List<string[]> Source3Errors
        {
            get
            {
                return _source3Errors;
            }
            set
            {
                _source3Errors = value;
            }
        }

        #endregion Properties - Validation

        #endregion Properties

        #region Methods

        #region Validation - Data Integrity

        /// <summary>
        /// Check if the GIS and database are in sync for the selected features.
        /// </summary>
        /// <param name="Messagecategory">The category of the message to display if the items are not in sync.</param>
        /// <param name="itemType">The type of item being checked.</param>
        /// <param name="itemTypes">The plural form of the item type, used for user messaging.</param>
        /// <param name="showMessage">Indicates whether to show a message if the items are not in sync.</param>
        /// <returns><c>true</c> if the GIS and database are in sync; otherwise, <c>false</c>.</returns>
        public bool CheckInSync(string Messagecategory, string itemTypes = "", bool showMessage = true)
        {
            // Set plural item types if not provided.
            string itemType;
            if (itemTypes != "")
                itemType = itemTypes + " feature";
            else
                itemType = "Feature";

            // Check if the selected features in GIS have no INCID (i.e. they are new features that
            // have not yet been registered in the database).
            if (_selectedFeaturesInGISCount > 0 && _selectedIncidsInGISCount == 0)
            {
                if (showMessage)
                    ShowInfo($"{itemType}{(_selectedFeaturesInGISCount == 1 ? " has" : "s have")} no INCID and {(_selectedFeaturesInGISCount == 1 ? "has" : "have")} not been registered in the database.", Messagecategory);
                return false;
            }

            // Check if the GIS features have been physically split by the user but not processed in HLU yet.
            if ((_currentIncidToidsInGISCount == _currentIncidToidsInDBCount) &&
               (_currentIncidFragsInGISCount > _currentIncidFragsInDBCount))
            {
                // Show informational message that physical split can be performed if desired.
                if (showMessage)
                    ShowInfo($"{itemType}{(_currentIncidFragsInGISCount == 1 ? "" : "s")} split in GIS but not physically split using HLU Tool.", Messagecategory);
            }
            // Check if there are multiple fragments in GIS that share the same incid and toid.
            // Physical merge is not applicable for point features.
            else if (_selectedFragsInGISCount > 1 &&
                (_selectedIncidsInGISCount == 1) && (_selectedToidsInGISCount == 1) &&
                (_gisApp == null || _gisApp.HluGeometryType != HluGeometryTypes.Point))
            {
                // Show informational message that physical merge can be performed if desired.
                if (showMessage)
                    ShowInfo("Physical merge possible - selected features share the same INCID and TOID.", MessageCategory.GIS);
            }
            // Check if the GIS and database are in sync.
            else if ((_currentIncidToidsInGISCount > _currentIncidToidsInDBCount) ||
               (_currentIncidFragsInGISCount > _currentIncidFragsInDBCount))
            {
                // Show warning message that the features and database are not in sync and may need to be fixed.
                if (showMessage)
                    ShowWarning($"{itemType}{(_currentIncidFragsInGISCount == 1 ? "" : "s")} not found in database.", Messagecategory);

                return false;
            }

            return true;
        }

        /// <summary>
        /// Checks if there are any valid ihs matrix rows.
        /// </summary>
        /// <returns><c>true</c> if there are valid ihs matrix rows; otherwise, <c>false</c>.</returns>
        private bool CheckIhsMatrix()
        {
            if ((_hluDS == null) || (_hluTableAdapterMgr == null))
                return false;

            if (Incid == null)
                return false;

            if (IsBulkMode)
                return true;

            if (_incidIhsMatrixRows == null)
            {
                HluDataSet.incid_ihs_matrixDataTable ihsMatrixTable = _hluDS.incid_ihs_matrix;
                _incidIhsMatrixRows = GetIncidChildRowsDb([Incid],
                    _hluTableAdapterMgr.incid_ihs_matrixTableAdapter, ref ihsMatrixTable);
            }

            return _incidIhsMatrixRows != null;
            //return true;
        }

        /// <summary>
        /// Removes the incid ihs matrix rows.
        /// </summary>
        public void RemoveIncidIhsMatrixRows()
        {
            // Check if there are any valid ihs matrix rows.
            if (CheckIhsMatrix())
            {
                for (int i = 0; i < _incidIhsMatrixRows.Length; i++)
                {
                    if (_incidIhsMatrixRows[i].RowState != DataRowState.Detached)
                        _incidIhsMatrixRows[i].Delete();
                    _incidIhsMatrixRows[i] = null;
                }
            }
        }

        /// <summary>
        /// Checks if there are any valid ihs formation rows.
        /// </summary>
        /// <returns><c>true</c> if there are valid ihs formation rows; otherwise, <c>false</c>.</returns>
        private bool CheckIhsFormation()
        {
            if ((_hluDS == null) || (_hluTableAdapterMgr == null))
                return false;

            if (Incid == null)
                return false;

            if (IsBulkMode)
                return true;

            if (_incidIhsFormationRows == null)
            {
                HluDataSet.incid_ihs_formationDataTable ihsFormationTable = _hluDS.incid_ihs_formation;
                _incidIhsFormationRows = GetIncidChildRowsDb([Incid],
                    _hluTableAdapterMgr.incid_ihs_formationTableAdapter, ref ihsFormationTable);
            }
            return _incidIhsFormationRows != null;
        }

        /// <summary>
        /// Removes the incid ihs formation rows.
        /// </summary>
        public void RemoveIncidIhsFormationRows()
        {
            // Check if there are any valid ihs formation rows.
            if (CheckIhsFormation())
            {
                for (int i = 0; i < _incidIhsFormationRows.Length; i++)
                {
                    if (_incidIhsFormationRows[i].RowState != DataRowState.Detached)
                        _incidIhsFormationRows[i].Delete();
                    _incidIhsFormationRows[i] = null;
                }
            }
        }

        /// <summary>
        /// Checks if there are any valid ihs management rows.
        /// </summary>
        /// <returns><c>true</c> if there are valid ihs management rows; otherwise, <c>false</c>.</returns>
        private bool CheckIhsManagement()
        {
            if ((_hluDS == null) || (_hluTableAdapterMgr == null))
                return false;

            if (Incid == null)
                return false;

            if (IsBulkMode)
                return true;

            if (_incidIhsManagementRows == null)
            {
                HluDataSet.incid_ihs_managementDataTable ihsManagementTable = _hluDS.incid_ihs_management;
                _incidIhsManagementRows = GetIncidChildRowsDb([Incid],
                    _hluTableAdapterMgr.incid_ihs_managementTableAdapter, ref ihsManagementTable);
            }

            return _incidIhsManagementRows != null;
        }

        /// <summary>
        /// Removes the incid ihs management rows.
        /// </summary>
        public void RemoveIncidIhsManagementRows()
        {
            // Check if there are any valid ihs management rows.
            if (CheckIhsManagement())
            {
                for (int i = 0; i < _incidIhsManagementRows.Length; i++)
                {
                    if (_incidIhsManagementRows[i].RowState != DataRowState.Detached)
                        _incidIhsManagementRows[i].Delete();
                    _incidIhsManagementRows[i] = null;
                }
            }
        }

        /// <summary>
        /// Checks if there are any valid ihs complex rows.
        /// </summary>
        /// <returns><c>true</c> if there are valid ihs complex rows; otherwise, <c>false</c>.</returns>
        private bool CheckIhsComplex()
        {
            if ((_hluDS == null) || (_hluTableAdapterMgr == null))
                return false;

            if (Incid == null)
                return false;

            if (IsBulkMode)
                return true;

            if (_incidIhsComplexRows == null)
            {
                HluDataSet.incid_ihs_complexDataTable ihsComplexTable = _hluDS.incid_ihs_complex;
                _incidIhsComplexRows = GetIncidChildRowsDb([Incid],
                    _hluTableAdapterMgr.incid_ihs_complexTableAdapter, ref ihsComplexTable);
            }

            return _incidIhsComplexRows != null;
        }

        /// <summary>
        /// Removes the incid ihs complex rows.
        /// </summary>
        public void RemoveIncidIhsComplexRows()
        {
            // Check if there are any valid ihs complex rows.
            if (CheckIhsComplex())
            {
                for (int i = 0; i < _incidIhsComplexRows.Length; i++)
                {
                    if (_incidIhsComplexRows[i].RowState != DataRowState.Detached)
                        _incidIhsComplexRows[i].Delete();
                    _incidIhsComplexRows[i] = null;
                }
            }
        }

        #endregion Validation - Data Integrity

        #region Dirty Checks

        /// <summary>
        /// Determines whether any of the incid tables are dirty.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if dirty otherwise, <c>false</c>.
        /// </returns>
        internal bool IsDirtyIncid()
        {
            // If there is no current row there can't be any changes. This also prevents false
            // positives for changes when the current row is null in Bulk Update mode.
            if (_incidCurrentRow == null)
                return false;

            // In Bulk Update mode the current row is Detached (created via
            // NewincidRow). The clone is taken of the blank row after ClearForm,
            // so CompareIncidCurrentRowClone detects any field the user has
            // touched � identical to how normal mode works.
            // In normal mode the row must be attached to avoid false positives.
            bool rowIsUsable = BulkUpdateMode
                ? _incidCurrentRowClone != null
                : _incidCurrentRow.RowState != DataRowState.Detached;

            if (!rowIsUsable)
                return false;

            //// In Bulk Update mode the current row is always Detached (created via
            //// NewincidRow and never added to the table). Treat any non-null field
            //// value as a pending change rather than requiring a row-state check.
            //if (BulkUpdateMode)
            //    return !String.IsNullOrEmpty(_incidPrimary) ||
            //        !String.IsNullOrEmpty(_incidLegacyHabitat) ||
            //        (_incidSecondaryHabitats != null && _incidSecondaryHabitats.Count > 0);

            // Normal mode: row must be attached and either the primary has changed
            // or the row clone differs from the current row.
            return (_incidCurrentRow.Ishabitat_primaryNull() &&
                        !String.IsNullOrEmpty(_incidPrimary)) ||
                   (!_incidCurrentRow.Ishabitat_primaryNull() &&
                        String.IsNullOrEmpty(_incidPrimary)) ||
                   (_incidPrimary != _incidCurrentRow.habitat_primary) ||
                   !CompareIncidCurrentRowClone();
        }

        /// <summary>
        /// Determines whether the incid ihs matrix table is dirty.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if dirty otherwise, <c>false</c>.
        /// </returns>
        internal bool IsDirtyIncidIhsMatrix()
        {
            // If there are no ihs matrix rows there can't be any changes. This also prevents false
            // positives for changes when the ihs matrix rows are null in Bulk Update mode.
            if (_incidIhsMatrixRows != null)
            {
                // If the number of ihs matrix rows doesn't match the original count consider the
                // table dirty without further checks.
                if (_incidIhsMatrixRows.Count(r => r != null) != _origIncidIhsMatrixCount)
                    return true;

                // If any of the ihs matrix rows have unsaved changes consider the table dirty.
                foreach (DataRow r in _incidIhsMatrixRows)
                    if (ViewModelWindowMainHelpers.RowIsDirty(r))
                        return true;

                return false;
            }

            return _origIncidIhsMatrixCount != 0;
        }

        /// <summary>
        /// Determines whether the incid ihs formation table is dirty.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if dirty otherwise, <c>false</c>.
        /// </returns>
        internal bool IsDirtyIncidIhsFormation()
        {
            // If there are no ihs formation rows there can't be any changes. This also prevents
            // false positives for changes when the ihs formation rows are null in Bulk Update mode.
            if (_incidIhsFormationRows != null)
            {
                // If the number of ihs formation rows doesn't match the original count consider the
                // table dirty without further checks.
                if (_incidIhsFormationRows.Count(r => r != null) != _origIncidIhsFormationCount)
                    return true;

                // If any of the ihs formation rows have unsaved changes consider the table dirty.
                foreach (DataRow r in _incidIhsFormationRows)
                    if (ViewModelWindowMainHelpers.RowIsDirty(r))
                        return true;

                return false;
            }
            return _origIncidIhsFormationCount != 0;
        }

        /// <summary>
        /// Determines whether the incid ihs management table is dirty.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if dirty otherwise, <c>false</c>.
        /// </returns>
        internal bool IsDirtyIncidIhsManagement()
        {
            // If there are no ihs management rows there can't be any changes. This also prevents
            // false positives for changes when the ihs management rows are null in Bulk Update mode.
            if (_incidIhsManagementRows != null)
            {
                // If the number of ihs management rows doesn't match the original count consider
                // the table dirty without further checks.
                if (_incidIhsManagementRows.Count(r => r != null) != _origIncidIhsManagementCount)
                    return true;

                // If any of the ihs management rows have unsaved changes consider the table dirty.
                foreach (DataRow r in _incidIhsManagementRows)
                    if (ViewModelWindowMainHelpers.RowIsDirty(r))
                        return true;

                return false;
            }
            return _origIncidIhsManagementCount != 0;
        }

        /// <summary>
        /// Determines whether the incid ihs complex table is dirty.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if dirty otherwise, <c>false</c>.
        /// </returns>
        internal bool IsDirtyIncidIhsComplex()
        {
            // If there are no ihs complex rows there can't be any changes. This also prevents false
            // positives for changes when the ihs complex rows are null in Bulk Update mode.
            if (_incidIhsComplexRows != null)
            {
                // If the number of ihs complex rows doesn't match the original count consider the
                // table dirty without further checks.
                if (_incidIhsComplexRows.Count(r => r != null) != _origIncidIhsComplexCount)
                    return true;

                // If any of the ihs complex rows have unsaved changes consider the table dirty.
                foreach (DataRow r in _incidIhsComplexRows)
                    if (ViewModelWindowMainHelpers.RowIsDirty(r))
                        return true;

                return false;
            }
            return _origIncidIhsComplexCount != 0;
        }

        /// <summary>
        /// Determines whether the incid secondary table is dirty.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if dirty otherwise, <c>false</c>.
        /// </returns>
        internal bool IsDirtyIncidSecondary()
        {
            // If there are no secondary habitats there can't be any changes. This also prevents false
            // positives for changes when the secondary habitats are null in Bulk Update mode.
            if (_incidSecondaryHabitats == null)
                return false;

            // If any secondary habitat rows have been marked for deletion consider the table dirty
            // without further checks.
            if (_incidSecondaryRows.Any(r => r.RowState == DataRowState.Deleted))
                return true;

            // If there are any secondary habitat rows that are new or have unsaved changes consider
            // the table dirty without further checks.
            if (_incidSecondaryHabitats != null)
            {
                if (_incidSecondaryHabitats.Any(sh => IncidSecondaryRowDirty(sh)))
                    return true;
            }

            // If the number of secondary habitat rows doesn't match the number of secondary
            // habitats consider the table dirty without further checks.
            if ((_incidSecondaryRows != null) && (_incidSecondaryHabitats.Count !=
                _incidSecondaryRows.Length))
                return true;

            // If any of the secondary habitat rows have unsaved changes consider the table dirty.
            if (_incidSecondaryRows != null)
            {
                foreach (DataRow r in _incidSecondaryRows)
                    if (ViewModelWindowMainHelpers.RowIsDirty(r))
                        return true;
            }
            return false;
        }

        /// <summary>
        /// Determines whether the incid condition table is dirty.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if dirty otherwise, <c>false</c>.
        /// </returns>
        internal bool IsDirtyIncidCondition()
        {
            // In Bulk Update mode condition rows are always Detached so RowIsDirty
            // returns false and the count always matches _origIncidConditionCount.
            // Instead treat any row with a non-null condition value as a pending change.
            if (BulkUpdateMode)
                return _incidConditionRows != null &&
                    _incidConditionRows.Any(r => r != null && !r.IsNull(r.Table.Columns["condition"].Ordinal));

            // If there are any condition rows then check for changes.
            if (_incidConditionRows != null)
            {
                // If the number of condition rows doesn't match the original count consider the table dirty without further checks.
                if (_incidConditionRows.Count(r => r != null) != _origIncidConditionCount)
                    return true;

                // If any of the condition rows have unsaved changes consider the table dirty.
                foreach (DataRow r in _incidConditionRows)
                    if (ViewModelWindowMainHelpers.RowIsDirty(r))
                        return true;

                return false;
            }

            // No condition rows, consider the table dirty if there were originally any condition rows.
            return _origIncidConditionCount != 0;
        }

        /// <summary>
        /// Determines whether the incid bap table is dirty.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if dirty otherwise, <c>false</c>.
        /// </returns>
        internal bool IsDirtyIncidBap()
        {
            // If there are no BAP environments there can't be any changes. This also prevents false
            // positives for changes when the BAP environments are null in Bulk Update mode.
            if (_incidBapRowsAuto == null)
                return false;

            // If any BAP environment rows have been marked for deletion consider the table dirty
            if (_incidBapRows.Any(r => r.RowState == DataRowState.Deleted))
                return true;

            // If there are any BAP environment rows that are new or have unsaved changes consider
            // the table dirty without further checks.
            int incidBapRowsAutoNum = 0;
            if (_incidBapRowsAuto != null)
            {
                incidBapRowsAutoNum = _incidBapRowsAuto.Count;
                if (_incidBapRowsAuto.Any(be => IncidBapRowDirty(be)))
                    return true;
            }

            // If there are any user-added BAP environment rows that are new or have unsaved changes
            // consider the table dirty without further checks.
            int incidBapRowsAutoUserNum = 0;
            if (_incidBapRowsUser != null)
            {
                incidBapRowsAutoUserNum = _incidBapRowsUser.Count;
                if (_incidBapRowsUser.Any(be => IncidBapRowDirty(be)))
                    return true;
            }

            // If the number of BAP environment rows doesn't match the number of BAP environments
            // consider the table dirty without further checks.
            if ((_incidBapRows != null) && (incidBapRowsAutoNum + incidBapRowsAutoUserNum !=
                _incidBapRows.Length))
                return true;

            // If any of the BAP environment rows have unsaved changes consider the table dirty.
            if (_incidBapRows != null)
            {
                foreach (DataRow r in _incidBapRows)
                    if (ViewModelWindowMainHelpers.RowIsDirty(r))
                        return true;
            }

            return false;
        }

        /// <summary>
        /// Determines whether the incid sources table is dirty.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if dirty otherwise, <c>false</c>.
        /// </returns>
        private bool IsDirtyIncidSources()
        {
            // In Bulk Update mode source rows are always Detached so RowIsDirty
            // returns false and _incidSourcesRows is empty so the count always
            // matches _origIncidSourcesCount (0). Instead treat any row with a
            // real source_id (i.e. not the sentinel Int32.MinValue) as a pending change.
            if (BulkUpdateMode)
                return _incidSourcesRows != null &&
                    _incidSourcesRows.Any(r => r != null && r.source_id != Int32.MinValue);

            // If there are any source rows then check for changes.
            if (_incidSourcesRows != null)
            {
                // If the number of source rows doesn't match the original count consider the table
                // dirty without further checks.
                if (_incidSourcesRows.Count(r => r != null) != _origIncidSourcesCount)
                    return true;

                // Check if any of the source rows have unsaved changes. If so consider the table dirty.
                foreach (DataRow r in _incidSourcesRows)
                    if (ViewModelWindowMainHelpers.RowIsDirty(r))
                        return true;

                return false;
            }

            // No source rows, consider the table dirty if there were originally any source rows.
            return _origIncidSourcesCount != 0;
        }

        /// <summary>
        /// Determines whether the incid osmm updates table is dirty.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if dirty otherwise, <c>false</c>.
        /// </returns>
        internal bool IsDirtyIncidOSMMUpdates()
        {
            // If there are any osmm updates rows then check for changes.
            if (_incidOSMMUpdatesRows != null)
            {
                // Check if any of the osmm updates rows have unsaved changes. If so consider the table dirty.
                foreach (DataRow r in _incidOSMMUpdatesRows)
                    if (ViewModelWindowMainHelpers.RowIsDirty(r))
                        return true;
            }

            return false;
        }

        /// <summary>
        /// Determines whether the specified secondary habitat row is considered dirty, indicating that it is new or has
        /// unsaved changes compared to the current data set.
        /// </summary>
        /// <remarks>A row is considered dirty if it does not exist in the current data set, has been
        /// added but is invalid, or any of its values differ from the corresponding stored row. This method ignores
        /// rows marked as deleted.</remarks>
        /// <param name="sh">The secondary habitat row to evaluate for changes.</param>
        /// <returns><c>true</c> if the row is new or has unsaved changes; otherwise, <c>false</c>.</returns>
        private bool IncidSecondaryRowDirty(SecondaryHabitat sh)
        {
            // Get non-deleted rows with the same secondary_id as the specified row.
            var q = _incidSecondaryRows.Where(r => r.RowState != DataRowState.Deleted && r.secondary_id == sh.Secondary_id);
            switch (q.Count())
            {
                case 0:
                    // If there are no such rows then the specified row must be new.
                    return true;

                case 1:
                    // If there is one such row then compare it to the specified row to determine if
                    // there are unsaved changes.
                    if (!sh.IsValid() && sh.IsAdded)
                        return true;

                    HluDataSet.incid_secondaryRow oldRow = q.ElementAt(0);
                    object[] itemArray = sh.ToItemArray();
                    for (int i = 0; i < itemArray.Length; i++)
                    {
                        if (oldRow.IsNull(i))
                        {
                            if (itemArray[i] != null)
                                return true;
                        }
                        else if (!oldRow[i].Equals(itemArray[i]))
                        {
                            return true;
                        }
                    }
                    return false;

                default:
                    // If there are multiple such rows then there must be a duplicate secondary
                    // habitat and the specified row must be new or have unsaved changes.
                    return true;
            }
        }

        /// <summary>
        /// Determines whether the specified BAP environment row is considered dirty, indicating that it is new or has
        /// unsaved changes compared to the current data set.
        /// </summary>
        /// <param name="be">The BAP environment row to evaluate for changes.</param>
        /// <returns><c>true</c> if the row is new or has unsaved changes; otherwise, <c>false</c>.</returns>
        private bool IncidBapRowDirty(BapEnvironment be)
        {
            // Get non-deleted rows with the same bap_id as the specified row.
            var q = _incidBapRows.Where(r => r.RowState != DataRowState.Deleted && r.bap_id == be.Bap_id);
            switch (q.Count())
            {
                case 0:
                    // If there are no such rows then the specified row must be new.
                    return true;

                case 1:
                    // Only flag an incid_bap row that is invalid as dirty if it has
                    // been added by the user. This allows existing records to be
                    // viewed in the user interface without warning the user that
                    // the data has changed.
                    if (!be.IsValid() && be.IsAdded)
                        return true;

                    HluDataSet.incid_bapRow oldRow = q.ElementAt(0);
                    object[] itemArray = be.ToItemArray();
                    for (int i = 0; i < itemArray.Length; i++)
                    {
                        if (oldRow.IsNull(i))
                        {
                            if (itemArray[i] != null)
                                return true;
                        }
                        else if (!oldRow[i].Equals(itemArray[i]))
                        {
                            return true;
                        }
                    }
                    return false;

                default:
                    // If there are multiple such rows then there must be a duplicate BAP environment
                    return true;
            }
        }

        #endregion Dirty Checks

        #region Validation

        /// <summary>
        /// Determines whether the specified DataRow contains non-null values for all columns that do not allow nulls.
        /// </summary>
        /// <remarks>Columns that allow null values are not considered when determining completeness. If
        /// the DataRow is null, the method returns false.</remarks>
        /// <param name="r">The DataRow to evaluate for completeness. Cannot be null.</param>
        /// <returns><c>true</c> if all columns in the row that do not allow nulls contain non-null values; otherwise, <c>false</c>.</returns>
        internal bool IsCompleteRow(DataRow r)
        {
            if (r == null)
                return false;

            foreach (DataColumn c in r.Table.Columns)
            {
                if (!c.AllowDBNull && r.IsNull(c))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Validates the condition fields and returns a list of errors for missing or invalid values.
        /// </summary>
        /// <remarks>Each error entry identifies a specific field and describes the validation issue. This
        /// method checks for required relationships between the condition, its qualifier, and its date, and reports
        /// errors if any required field is missing or invalid.</remarks>
        /// <returns>A list of string arrays, where each array contains the field name and the corresponding error message. The
        /// list is empty if all condition fields are valid.</returns>
        private List<string[]> ValidateCondition()
        {
            List<string[]> errors = [];

            // Validate the condition fields if no condition has been entered
            if (IncidCondition == null)
            {
                if (IncidConditionQualifier != null)
                    errors.Add(["IncidConditionQualifier", "Error: Condition qualifier is not valid without a condition"]);
                if (IncidConditionDate != null)
                    errors.Add(["IncidConditionDate", "Error: Condition date is not valid without a condition"]);
            }
            else
            {
                // Check the condition fields if a condition has been entered
                if (IncidConditionQualifier == null)
                    errors.Add(["IncidConditionQualifier", "Error: Condition qualifier is mandatory for a condition"]);
                if (IncidConditionDate == null)
                    errors.Add(["IncidConditionDate", "Error: Condition date is mandatory for a condition"]);
                else if (IncidConditionDate.IsBad)
                    errors.Add(["IncidConditionDate", "Error: Invalid condition vague date"]);
            }

            return errors;
        }

        /// <summary>
        /// Validates the primary source fields and returns a list of validation errors, if any are found.
        /// </summary>
        /// <remarks>This method checks for required fields, valid values, and logical consistency among
        /// the primary source fields. It also enforces special rules when operating in OSMM Bulk Update mode. Each
        /// error is represented as a two-element array: the first element is the field name, and the second is the
        /// error message.</remarks>
        /// <returns>A list of string arrays, where each array contains the field name and the corresponding error message. The
        /// list is empty if no validation errors are found.</returns>
        private List<string[]> ValidateSource1()
        {
            List<string[]> errors = [];

            Nullable<int> source1Id = IncidSource1Id;
            Nullable<int> source2Id = IncidSource2Id;
            Nullable<int> source3Id = IncidSource3Id;

            // Validate the source if it is real
            if (source1Id != null && source1Id != Int32.MinValue)
            {
                // Check the source id is found in the lookup table
                EnumerableRowCollection<HluDataSet.lut_sourcesRow> rows =
                    HluDataset.lut_sources.Where(r => r.source_id == source1Id);
                if (!rows.Any())
                    errors.Add(["IncidSource1Id", "Error: Source name is mandatory for each source"]);
                if (IncidSource1Date == null)
                    errors.Add(["IncidSource1Date", "Error: Date is mandatory for each source"]);
                else if (IncidSource1Date.IsBad)
                    errors.Add(["IncidSource1Date", "Error: Invalid vague date"]);
                if (String.IsNullOrEmpty(IncidSource1HabitatClass))
                    errors.Add(["IncidSource1HabitatClass", "Error: Habitat class is mandatory for each source"]);
                else if ((IncidSource1HabitatClass.Equals("none", StringComparison.CurrentCultureIgnoreCase)) != String.IsNullOrEmpty(IncidSource1HabitatType))
                    errors.Add(["IncidSource1HabitatType", "Error: Habitat type is mandatory if habitat class is filled in"]);

                // Use the skip value from settings
                string skipVal = Settings.Default.SourceImportanceSkip;
                if (String.IsNullOrEmpty(IncidSource1BoundaryImportance))
                {
                    errors.Add(["IncidSource1BoundaryImportance", "Error: Boundary importance is mandatory for each source"]);
                }
                else
                {
                    ValidateSourceDuplicates(@"IncidSource\d+BoundaryImportance", @"\d+", "1", skipVal, errors);

                    // Validates the source importances by ensuring that boundary and habitat importance
                    // values are applied in order (as specified in the settings).
                    ValidateSourceImportances(@"IncidSource\d+BoundaryImportance", @"\d+", "1", errors);
                }
                if (String.IsNullOrEmpty(IncidSource1HabitatImportance))
                {
                    errors.Add([ "IncidSource1HabitatImportance",
                        "Error: Habitat importance is mandatory for each source" ]);
                }
                else
                {
                    ValidateSourceDuplicates(@"IncidSource\d+HabitatImportance", @"\d+", "1", skipVal, errors);

                    // Validates the source importances by ensuring that boundary and habitat importance
                    // values are applied in order (as specified in the settings).
                    ValidateSourceImportances(@"IncidSource\d+HabitatImportance", @"\d+", "1", errors);
                }
            }
            else
            {
                // Validation for OSMM Bulk Update mode.
                if ((IsOsmmBulkMode) &&
                    (source2Id == null || source2Id == Int32.MinValue) &&
                    (source3Id == null || source3Id == Int32.MinValue))
                    errors.Add([ "IncidSource1Id",
                        "Error: At least one source must be specified" ]);
                if (IncidSource1Date != null)
                    errors.Add([ "IncidSource1Date",
                        "Error: Date cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource1HabitatClass))
                    errors.Add([ "IncidSource1HabitatClass",
                        "Error: Habitat class cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource1HabitatType))
                    errors.Add([ "IncidSource1HabitatType",
                        "Error: Habitat type cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource1BoundaryImportance))
                    errors.Add([ "IncidSource1BoundaryImportance",
                        "Error: Boundary importance cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource1HabitatImportance))
                    errors.Add([ "IncidSource1HabitatImportance",
                        "Error: Habitat importance cannot be filled in if no source has been specified" ]);
            }

            return errors;
        }

        /// <summary>
        /// Validates the secondary source fields and returns a list of validation errors, if any are found.
        /// </summary>
        /// <remarks>Each validation error is represented as a two-element array: the first element is the
        /// name of the field with the error, and the second element is a descriptive error message. This method checks
        /// for required fields, valid values, and logical consistency among related fields for the secondary source. It
        /// should be called when validating user input or data integrity before processing or saving the secondary
        /// source information.</remarks>
        /// <returns>A list of string arrays, where each array contains the field name and the corresponding error message. The
        /// list is empty if no validation errors are found.</returns>
        private List<string[]> ValidateSource2()
        {
            List<string[]> errors = [];

            Nullable<int> source2Id = IncidSource2Id;

            // Validate the source if it is real
            if (source2Id != null && source2Id != Int32.MinValue)
            {
                // Check the source id is found in the lookup table
                EnumerableRowCollection<HluDataSet.lut_sourcesRow> rows =
                    HluDataset.lut_sources.Where(r => r.source_id == source2Id);
                if (!rows.Any())
                    errors.Add(["IncidSource1Id", "Error: Source name is mandatory for each source"]);
                if (IncidSource2Date == null)
                    errors.Add(["IncidSource2Date", "Error: Date is mandatory for each source"]);
                else if (IncidSource2Date.IsBad)
                    errors.Add(["IncidSource2Date", "Error: Invalid vague date"]);
                if (String.IsNullOrEmpty(IncidSource2HabitatClass))
                    errors.Add(["IncidSource2HabitatClass", "Error: Habitat class is mandatory for each source"]);
                else if ((IncidSource2HabitatClass.Equals("none", StringComparison.CurrentCultureIgnoreCase)) != String.IsNullOrEmpty(IncidSource2HabitatType))
                    errors.Add(["IncidSource2HabitatType", "Error: Habitat type is mandatory if habitat class is filled in"]);

                // Use the skip value from settings
                string skipVal = Settings.Default.SourceImportanceSkip;
                if (String.IsNullOrEmpty(IncidSource2BoundaryImportance))
                {
                    errors.Add(["IncidSource2BoundaryImportance", "Error: Boundary importance is mandatory for each source"]);
                }
                else
                {
                    ValidateSourceDuplicates(@"IncidSource\d+BoundaryImportance", @"\d+", "2", skipVal, errors);

                    // Validates the source importances by ensuring that boundary and habitat importance
                    // values are applied in order (as specified in the settings).
                    ValidateSourceImportances(@"IncidSource\d+BoundaryImportance", @"\d+", "2", errors);
                }
                if (String.IsNullOrEmpty(IncidSource2HabitatImportance))
                {
                    errors.Add([ "IncidSource2HabitatImportance",
                        "Error: Habitat importance is mandatory for each source" ]);
                }
                else
                {
                    ValidateSourceDuplicates(@"IncidSource\d+HabitatImportance", @"\d+", "2", skipVal, errors);

                    // Validates the source importances by ensuring that boundary and habitat importance
                    // values are applied in order (as specified in the settings).
                    ValidateSourceImportances(@"IncidSource\d+HabitatImportance", @"\d+", "2", errors);
                }
            }
            else
            {
                if (IncidSource2Date != null)
                    errors.Add([ "IncidSource2Date",
                        "Error: Date cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource2HabitatClass))
                    errors.Add([ "IncidSource2HabitatClass",
                        "Error: Habitat class cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource2HabitatType))
                    errors.Add([ "IncidSource2HabitatType",
                        "Error: Habitat type cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource2BoundaryImportance))
                    errors.Add([ "IncidSource2BoundaryImportance",
                        "Error: Boundary importance cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource2HabitatImportance))
                    errors.Add([ "IncidSource2HabitatImportance",
                        "Error: Habitat importance cannot be filled in if no source has been specified" ]);
            }

            return errors;
        }

        /// <summary>
        /// Validates the third source's data fields and returns a list of validation errors, if any are found.
        /// </summary>
        /// <remarks>Each validation error is represented as a two-element string array: the first element
        /// is the name of the field with the error, and the second element is a descriptive error message. Validation
        /// checks include required fields, lookup table existence, and logical consistency between related fields. This
        /// method does not throw exceptions for validation failures; all issues are reported in the returned
        /// list.</remarks>
        /// <returns>A list of string arrays, where each array contains the field name and the corresponding error message. The
        /// list is empty if no validation errors are found.</returns>
        private List<string[]> ValidateSource3()
        {
            List<string[]> errors = [];

            Nullable<int> source3Id = IncidSource3Id;

            // Validate the source if it is real
            if (source3Id != null && source3Id != Int32.MinValue)
            {
                // Check the source id is found in the lookup table
                EnumerableRowCollection<HluDataSet.lut_sourcesRow> rows =
                    HluDataset.lut_sources.Where(r => r.source_id == source3Id);
                if (!rows.Any())
                    errors.Add(["IncidSource1Id", "Error: Source name is mandatory for each source"]);
                if (IncidSource3Date == null)
                    errors.Add(["IncidSource3Date", "Error: Date is mandatory for each source"]);
                else if (IncidSource3Date.IsBad)
                    errors.Add(["IncidSource3Date", "Error: Invalid vague date"]);
                if (String.IsNullOrEmpty(IncidSource3HabitatClass))
                    errors.Add(["IncidSource3HabitatClass", "Error: Habitat class is mandatory for each source"]);
                else if ((IncidSource3HabitatClass.Equals("none", StringComparison.CurrentCultureIgnoreCase)) != String.IsNullOrEmpty(IncidSource3HabitatType))
                    errors.Add(["IncidSource3HabitatType", "Error: Habitat type is mandatory if habitat class is filled in"]);

                // Use the skip value from settings
                string skipVal = Settings.Default.SourceImportanceSkip;
                if (String.IsNullOrEmpty(IncidSource3BoundaryImportance))
                {
                    errors.Add(["IncidSource3BoundaryImportance", "Error: Boundary importance is mandatory for each source"]);
                }
                else
                {
                    ValidateSourceDuplicates(@"IncidSource\d+BoundaryImportance", @"\d+", "3", skipVal, errors);

                    // Validates the source importances by ensuring that boundary and habitat importance
                    // values are applied in order (as specified in the settings).
                    ValidateSourceImportances(@"IncidSource\d+BoundaryImportance", @"\d+", "3", errors);
                }
                if (String.IsNullOrEmpty(IncidSource3HabitatImportance))
                {
                    errors.Add([ "IncidSource3HabitatImportance",
                        "Error: Habitat importance is mandatory for each source" ]);
                }
                else
                {
                    ValidateSourceDuplicates(@"IncidSource\d+HabitatImportance", @"\d+", "3", skipVal, errors);

                    // Validates the source importances by ensuring that boundary and habitat importance
                    // values are applied in order (as specified in the settings).
                    ValidateSourceImportances(@"IncidSource\d+HabitatImportance", @"\d+", "3", errors);
                }
            }
            else
            {
                if (IncidSource3Date != null)
                    errors.Add([ "IncidSource3Date",
                        "Error: Date cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource3HabitatClass))
                    errors.Add([ "IncidSource3HabitatClass",
                        "Error: Habitat class cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource3HabitatType))
                    errors.Add([ "IncidSource3HabitatType",
                        "Error: Habitat type cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource3BoundaryImportance))
                    errors.Add([ "IncidSource3BoundaryImportance",
                        "Error: Boundary importance cannot be filled in if no source has been specified" ]);
                if (!String.IsNullOrEmpty(IncidSource3HabitatImportance))
                    errors.Add([ "IncidSource3HabitatImportance",
                        "Error: Habitat importance cannot be filled in if no source has been specified" ]);
            }

            return errors;
        }

        /// <summary>
        /// Validates the source importances by ensuring that boundary and habitat importance
        /// values are applied in order (as specified in the settings).
        /// </summary>
        /// <param name="propNamePat">Pattern for regular expression match of property name in current class.</param>
        /// <param name="propNamePatWildcard">Wildcard element in propNamePat.</param>
        /// <param name="propNameWildcardValCurrProp">Value of propNamePatWildcard for current property to be validated.</param>
        /// <param name="errors">List of errors, composed of name of property in error and error message.
        /// The error message is built by splitting propNamePat on propNamePatWildcard and prepending the
        /// last element of the split array with blanks added in front of capital letters to the string
        /// "must be applied in the order ...".</param>
        private void ValidateSourceImportances(string propNamePat, string propNamePatWildcard,
            string propNameWildcardValCurrProp, List<string[]> errors)
        {
            string propNameCheck = propNamePat.Replace(propNamePatWildcard, propNameWildcardValCurrProp);
            PropertyInfo propInf = this.GetType().GetProperty(propNameCheck);
            if (propInf == null)
                return;

            string skipVal = Settings.Default.SourceImportanceSkip;
            string ord1val = Settings.Default.SourceImportanceApply1;
            string ord2val = Settings.Default.SourceImportanceApply2;
            string ord3val = Settings.Default.SourceImportanceApply3;

            object checkVal = propInf.GetValue(this, null);
            if ((checkVal == null) || checkVal.Equals(skipVal))
                return;

            string[] split = propNamePat.Split([propNamePatWildcard], StringSplitOptions.None);
            string errMsg = String.Format("Error: {0}", split[^1]);

            string extractedWords = string.Join(" ",
                StringHelper.GetCapitalisedRegex().Matches(errMsg).Cast<Match>()
                .Select(m => errMsg.Substring(m.Index, m.Length)));

            errMsg = extractedWords + string.Format(" must be applied in the order {0}, {1} then {2}", ord1val, ord2val, ord3val);

            if (!String.IsNullOrEmpty(ord1val))
            {
                int ord1Sources = 0;
                foreach (PropertyInfo pi in this.GetType().GetProperties().Where(pn => Regex.IsMatch(pn.Name, propNamePat)))
                {
                    object compVal = pi.GetValue(this, null);
                    if ((compVal != null) && !compVal.Equals(skipVal) && compVal.Equals(ord1val))
                    {
                        ord1Sources += 1;
                    }
                }
                if (ord1Sources == 0 && checkVal.Equals(ord2val))
                    errors.Add([propNameCheck, errMsg]);
            }

            if (!String.IsNullOrEmpty(ord2val))
            {
                int ord2Sources = 0;
                foreach (PropertyInfo pi in this.GetType().GetProperties().Where(pn => Regex.IsMatch(pn.Name, propNamePat)))
                {
                    object compVal = pi.GetValue(this, null);
                    if ((compVal != null) && !compVal.Equals(skipVal) && compVal.Equals(ord2val))
                    {
                        ord2Sources += 1;
                    }
                }
                if (ord2Sources == 0 && checkVal.Equals(ord3val))
                    errors.Add([propNameCheck, errMsg]);
            }
        }

        /// <summary>
        /// Checks all properties of current class whose names follow a specified pattern for duplicate values.
        /// </summary>
        /// <param name="propNamePat">Pattern for regular expression match of property name in current class.</param>
        /// <param name="propNamePatWildcard">Wildcard element in propNamePat.</param>
        /// <param name="propNameWildcardValCurrProp">Value of propNamePatWildcard for current property to be validated.</param>
        /// <param name="skipVal">Value that may occur repeatedly (e.g. "none").</param>
        /// <param name="errors">List of errors, composed of name of property in error and error message.
        /// The error message is built by splitting propNamePat on propNamePatWildcard and prepending the
        /// last element of the split array with blanks added in front of capital letters to the string
        /// "of two sources cannot be equal for the same INCID".</param>
        private void ValidateSourceDuplicates(string propNamePat, string propNamePatWildcard,
            string propNameWildcardValCurrProp, object skipVal, List<string[]> errors)
        {
            string propNameCheck = propNamePat.Replace(propNamePatWildcard, propNameWildcardValCurrProp);
            PropertyInfo propInf = this.GetType().GetProperty(propNameCheck);
            if (propInf == null)
                return;

            object checkVal = propInf.GetValue(this, null);
            if ((checkVal == null) || checkVal.Equals(skipVal))
                return;

            string[] split = propNamePat.Split([propNamePatWildcard], StringSplitOptions.None);
            string errMsg = String.Format("Error: {0}", split[^1]);

            string extractedWords = string.Join(" ",
                StringHelper.GetCapitalisedRegex().Matches(errMsg).Cast<Match>()
                    .Select(m => errMsg.Substring(m.Index, m.Length)));

            errMsg = extractedWords + " of two sources cannot be equal for the same INCID";

            foreach (PropertyInfo pi in this.GetType().GetProperties().Where(pn => pn.Name != propNameCheck && Regex.IsMatch(pn.Name, propNamePat)))
            {
                if (pi.Name == propNameCheck)
                    continue;

                object compVal = pi.GetValue(this, null);
                if ((compVal != null) && !compVal.Equals(skipVal) && compVal.Equals(checkVal))
                {
                    errors.Add([propNameCheck, errMsg]);
                    errors.Add([pi.Name, errMsg]);
                }
            }
        }

        #endregion Validation

        #region Error Messages

        /// <summary>
        /// Gets the error message for the property with the given column name.
        /// </summary>
        /// <param name="columnName">The name of the column for which to retrieve the error message.</param>
        /// <param name="errorList">The list of errors to search.</param>
        /// <returns>The error message for the specified column, or null if no error exists.</returns>
        private string ErrorMessage(string columnName, List<string[]> errorList)
        {
            if (errorList != null)
            {
                IEnumerable<string[]> err = errorList.Where(s => s[0] == columnName);
                if (err.Any())
                    return err.ElementAt(0)[1];
            }
            return null;
        }

        /// <summary>
        /// Gets a list of all of the errors.
        /// </summary>
        /// <param name="errors">The list of errors to process.</param>
        /// <returns>A concatenated string of all error messages, or null if no errors exist.</returns>
        private string ErrorMessageList(List<string[]> errors)
        {
            if ((errors == null) || (errors.Count == 0))
                return null;

            StringBuilder sbMsg = new();

            foreach (string[] e in errors)
            {
                if ((e.Length == 2) && (!String.IsNullOrEmpty(e[1])))
                    sbMsg.Append(Environment.NewLine).Append(e[1]);
            }

            if (sbMsg.Length > 0)
            {
                sbMsg.Remove(0, 1);
                return sbMsg.ToString();
            }
            else
            {
                return null;
            }
        }

        /// <summary>
        /// Adds a column name to the list of errors if it is not already in the list.
        /// </summary>
        /// <param name="errorList">The list of errors to which the column name will be added.</param>
        /// <param name="columnName">The name of the column to add to the error list.</param>
        public void AddToErrorList(List<string> errorList, string columnName)
        {
            if (errorList.Contains(columnName))
                return;

            errorList.Add(columnName);
        }

        /// <summary>
        /// Removes a column name from the list of errors.
        /// </summary>
        /// <param name="errorList">The list of errors from which the column name will be removed.</param>
        /// <param name="columnName">The name of the column to remove from the error list.</param>
        public void RemoveFromErrorList(List<string> errorList, string columnName)
        {
            errorList.Remove(columnName);
        }

        /// <summary>
        /// Resets all warnings and errors.
        /// </summary>
        public void ResetWarningsErrors()
        {
            _habitatWarnings = [];
            _habitatErrors = [];
            _priorityWarnings = [];
            _priorityErrors = [];
            _detailsWarnings = [];
            _detailsErrors = [];
            _conditionWarnings = null;
            _conditionErrors = null;
            _source1Warnings = null;
            _source2Warnings = null;
            _source3Warnings = null;
            _source1Errors = null;
            _source2Errors = null;
            _source3Errors = null;
        }

        #endregion Error Messages

        #region Habitat Logic

        /// <summary>
        /// Actions when the primary code has been changed.
        /// </summary>
        /// <param name="incidPrimary">The incid primary.</param>
        private void NewPrimaryHabitat(string incidPrimary)
        {
            if (incidPrimary != null)
            {
                // Get the primary habitat row for the selected primary code.
                var primaryRow = _lutPrimary.Where(p => p.code == incidPrimary).ElementAt(0);

                // Set the primary habitat category.
                _incidPrimaryCategory = primaryRow.category;

                // Check if the primary habitat is a UKHAB code.
                bool isUkhab = primaryRow != null && primaryRow.habitat_class_code.Equals("UKHAB", StringComparison.OrdinalIgnoreCase);

                // Set NVC codes based on current primary habitat
                _incidNVCCodes = null;
                if (_primaryCodes != null)
                {
                    var q = _primaryCodes.Where(h => h.Code == _incidPrimary);
                    if (q.Any())
                        _incidNVCCodes = q.ElementAt(0).NVC_codes;
                }

                // For non-UKHAB primary codes allow any secondary code; for UKHAB
                // codes restrict to those linked via lut_primary_secondary.
                if (!isUkhab)
                {
                    // All secondary codes are valid for non-UKHAB primary habitats.
                    _secondaryCodesValid = SecondaryHabitatCodesAll;

                    // No restriction on valid secondary codes.
                    SecondaryHabitat.ValidSecondaryCodes = null;
                }
                else
                {
                    // Store all secondary habitat codes that are flagged as local for
                    // all secondary groups that relate to the primary habitat code.
                    _secondaryCodesValid = [.. (from s in SecondaryHabitatCodesAll
                                            join ps in _lutPrimarySecondary on s.code equals ps.code_secondary
                                            where (_incidPrimary == ps.code_primary || _incidPrimary.StartsWith(ps.code_primary))
                                            select s).OrderBy(r => r.sort_order).ThenBy(r => r.description)];

                    // Store the list of valid secondary codes.
                    SecondaryHabitat.ValidSecondaryCodes = _secondaryCodesValid.Select(s => s.code);
                }
            }
            else
            {
                _incidPrimaryCategory = null;
                _incidNVCCodes = null;
                _secondaryCodesValid = null;

                // Clear the list of valid secondary codes.
                SecondaryHabitat.ValidSecondaryCodes = null;
            }

            // Refresh the related fields
            OnPropertyChanged(nameof(NvcCodes));

            OnPropertyChanged(nameof(SecondaryGroupCodesValid));
            OnPropertyChanged(nameof(SecondaryGroupEnabled));
            SecondaryGroup = _defaultSecondaryGroup;
            OnPropertyChanged(nameof(SecondaryGroup));

            OnPropertyChanged(nameof(CanAddSecondaryHabitat));
            OnPropertyChanged(nameof(CanAddSecondaryHabitatList));

            // Refresh secondary table to re-trigger the validation.
            RefreshSecondaryHabitats();
        }

        /// <summary>
        /// Gets the secondary habitats.
        /// </summary>
        public void GetSecondaryHabitats()
        {
            // Remove any existing handlers before assigning a new collection.
            if (_incidSecondaryHabitats != null)
                _incidSecondaryHabitats.CollectionChanged -= IncidSecondaryHabitats_CollectionChanged;

            // Identify any secondary habitat rows that have not been marked as deleted.
            IEnumerable<HluDataSet.incid_secondaryRow> incidSecondaryRowsUndel =
                _incidSecondaryRows.Where(r => r.RowState != DataRowState.Deleted);

            // If there are any rows not marked as deleted add them to the collection.
            if (incidSecondaryRowsUndel != null)
            {
                // Create SecondaryHabitat objects first so that the numeric Secondary_habitat_int
                // property is available for ordering (matching the sort applied in RefreshSecondaryHabitats).
                IEnumerable<SecondaryHabitat> secondaryHabitats = incidSecondaryRowsUndel.Select(r => new SecondaryHabitat(IsBulkMode, r));

                // Order the secondary codes as required
                _incidSecondaryHabitats = _secondaryCodeOrder switch
                {
                    "As entered" => new ObservableCollection<SecondaryHabitat>(
                           secondaryHabitats.OrderBy(sh => sh.Secondary_id)),
                    "By code" => new ObservableCollection<SecondaryHabitat>(
                           secondaryHabitats.OrderBy(sh => sh.Secondary_habitat_int)),
                    _ => new ObservableCollection<SecondaryHabitat>(
                           secondaryHabitats.OrderBy(sh => sh.Secondary_id))
                };
            }
            else
            {
                // Otherwise there can't be any secondary habitat rows so
                // set a new collection.
                _incidSecondaryHabitats = [];
            }

            // Track any changes to the user rows collection.
            _incidSecondaryHabitats.CollectionChanged += IncidSecondaryHabitats_CollectionChanged;

            // Set the new list of secondary habitat rows for the class.
            SecondaryHabitat.SecondaryHabitatList = _incidSecondaryHabitats;

            // Set the validation option in the secondary habitat environment.
            SecondaryHabitat.PrimarySecondaryCodeValidation = _primarySecondaryCodeValidation;

            // Check if there are any errors in the secondary habitat records to see
            // if the Habitats tab label should be flagged as also in error.
            if (_incidSecondaryHabitats != null && _incidSecondaryHabitats.Count > 0)
            {
                int countInvalid = _incidSecondaryHabitats.Count(sh => !sh.IsValid());
                if (countInvalid > 0)
                    AddToErrorList(_habitatErrors, "SecondaryHabitat");
                else
                    RemoveFromErrorList(_habitatErrors, "SecondaryHabitat");
            }
            else
                RemoveFromErrorList(_habitatErrors, "SecondaryHabitat");

            OnPropertyChanged(nameof(IncidSecondaryHabitats));
            OnPropertyChanged(nameof(HabitatSecondariesMandatory));
            OnPropertyChanged(nameof(HabitatTabLabel));
        }

        /// <summary>
        /// Add a secondary habitat.
        /// </summary>
        /// <param name="bulkUpdateMode">Whether the application is in Bulk Update mode.</param>
        /// <param name="secondary_id">The ID of the secondary habitat.</param>
        /// <param name="incid">The incid associated with the secondary habitat.</param>
        /// <param name="secondary_habitat">The name of the secondary habitat.</param>
        /// <param name="secondary_group">The group of the secondary habitat.</param>
        /// <returns><c>true</c> if the secondary habitat was added successfully; otherwise, <c>false</c>.</returns>
        public bool AddSecondaryHabitat(bool bulkUpdateMode, int secondary_id, string incid, string secondary_habitat, string secondary_group)
        {
            // Store old secondary habitats list
            ObservableCollection<SecondaryHabitat> oldSecondaryHabs = _incidSecondaryHabitats;

            // Remove any existing handlers before assigning a new collection.
            if (_incidSecondaryHabitats != null)
                _incidSecondaryHabitats.CollectionChanged -= IncidSecondaryHabitats_CollectionChanged;

            // If there are any existing rows add the new row the collection
            // and then sort them.
            if (_incidSecondaryHabitats != null)
                _incidSecondaryHabitats.Add(new SecondaryHabitat(bulkUpdateMode, -1, Incid, secondary_habitat, secondary_group));
            else
            {
                // Otherwise there can't be any secondary habitat rows so
                // just create a new collection and add the new row.
                _incidSecondaryHabitats = [new SecondaryHabitat(bulkUpdateMode, -1, Incid, secondary_habitat, secondary_group)];
            }

            // Track any changes to the user rows collection.
            _incidSecondaryHabitats.CollectionChanged += IncidSecondaryHabitats_CollectionChanged;

            // Set the new list of secondary habitat rows for the class.
            SecondaryHabitat.SecondaryHabitatList = _incidSecondaryHabitats;

            // Track when the secondary habitat records have changed so that the apply
            // button will appear.
            Changed = true;

            return (_incidSecondaryHabitats == null || (oldSecondaryHabs != null && _incidSecondaryHabitats != oldSecondaryHabs));
        }

        /// <summary>
        /// Refresh the secondary habitat table.
        /// </summary>
        public void RefreshSecondaryHabitats()
        {
            // If there are any existing rows then (re)sort them.
            if (_incidSecondaryHabitats != null)
            {
                // Remove any existing handlers before assigning a new collection.
                _incidSecondaryHabitats.CollectionChanged -= IncidSecondaryHabitats_CollectionChanged;

                // Order the secondary codes as required
                _incidSecondaryHabitats = _secondaryCodeOrder switch
                {
                    "As entered" => new ObservableCollection<SecondaryHabitat>(
                            _incidSecondaryHabitats.OrderBy(r => r.Secondary_id)),
                    "By code" => new ObservableCollection<SecondaryHabitat>(
                            _incidSecondaryHabitats.OrderBy(r => r.Secondary_habitat_int)),
                    _ => new ObservableCollection<SecondaryHabitat>(
                            _incidSecondaryHabitats.OrderBy(r => r.Secondary_id))
                };

                // Track any changes to the user rows collection.
                _incidSecondaryHabitats.CollectionChanged += IncidSecondaryHabitats_CollectionChanged;

                // Check if there are any errors in the secondary habitat records to see
                // if the Habitats tab label should be flagged as also in error.
                if (_incidSecondaryHabitats.Count > 0)
                {
                    int countInvalid = _incidSecondaryHabitats.Count(sh => !sh.IsValid());
                    if (countInvalid > 0)
                        AddToErrorList(_habitatErrors, "SecondaryHabitat");
                    else
                        RemoveFromErrorList(_habitatErrors, "SecondaryHabitat");
                }
                else
                    RemoveFromErrorList(_habitatErrors, "SecondaryHabitat");

                OnPropertyChanged(nameof(IncidSecondaryHabitats));
                OnPropertyChanged(nameof(HabitatSecondariesMandatory));
                OnPropertyChanged(nameof(HabitatTabLabel));
            }
        }

        /// <summary>
        /// Actions when the secondary habitats have been changed, including validation and refreshing of related fields.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void IncidSecondaryHabitats_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(Error));

            // Track when the secondary habitat records have changed so that the apply
            // button will appear.
            Changed = true;

            // Check if there are any errors in the secondary habitat records to see
            // if the Habitats tab label should be flagged as also in error.
            if (_incidSecondaryHabitats != null && _incidSecondaryHabitats.Count > 0)
            {
                int countInvalid = _incidSecondaryHabitats.Count(sh => !sh.IsValid());
                if (countInvalid > 0)
                    AddToErrorList(_habitatErrors, "SecondaryHabitat");
                else
                    RemoveFromErrorList(_habitatErrors, "SecondaryHabitat");
            }
            else
            {
                RemoveFromErrorList(_habitatErrors, "SecondaryHabitat");
            }

            // Update the list of secondary habitat rows for the class.
            SecondaryHabitat.SecondaryHabitatList = _incidSecondaryHabitats;

            // Refresh secondary table and summary.
            RefreshSecondaryHabitats();
            OnPropertyChanged(nameof(IncidSecondarySummary));
            OnPropertyChanged(nameof(HabitatSecondariesMandatory));

            // Refresh the BAP habitat environments (in case secondary codes
            // are, or should be, reflected).
            GetBapEnvironments();
            OnPropertyChanged(nameof(IncidBapHabitatsAuto));
            OnPropertyChanged(nameof(IncidBapHabitatsUser));
            OnPropertyChanged(nameof(BapHabitatsAutoEnabled));
            OnPropertyChanged(nameof(BapHabitatsUserEnabled));

            OnPropertyChanged(nameof(HabitatTabLabel));
        }

        #endregion Habitat Logic

        #region Priority Habitat Logic

        /// <summary>
        /// Gets all of the automatically assigned and user assigned bap environments.
        /// </summary>
        public void GetBapEnvironments()
        {
            // Remove any existing handlers before assigning a new collection.
            if (_incidBapRowsAuto != null)
                _incidBapRowsAuto.CollectionChanged -= IncidBapRowsAuto_CollectionChanged;
            if (_incidBapRowsUser != null)
                _incidBapRowsUser.CollectionChanged -= IncidBapRowsUser_CollectionChanged;

            IEnumerable<string> mandatoryBap = null;
            IEnumerable<HluDataSet.incid_bapRow> incidBapRowsUndel = null;
            if (IncidPrimary != null)
            {
                // Identify which primary BAP rows there should be from the
                // primary and secondary codes.
                mandatoryBap = MandatoryBapEnvironments(IncidPrimary, IncidSecondaryHabitats);

                // Identify any BAP rows (both auto generated and user added) that
                // have not been marked as deleted.
                incidBapRowsUndel = _incidBapRows.Where(r => r.RowState != DataRowState.Deleted);
            }

            // If there are any undeleted rows and the primary/secondary codes indicate that there
            // should be some primary BAP (auto) rows then sort out which of the undeleted rows are
            // the auto rows.
            if ((incidBapRowsUndel != null) && (mandatoryBap != null))
            {
                // primary BAP environments from DB (real bap_id) and new (bap_id = -1)
                IEnumerable<BapEnvironment> prevBapRowsAuto = null;
                IEnumerable<BapEnvironment> newBapRowsAuto = null;
                if (incidBapRowsUndel == null)
                {
                    prevBapRowsAuto = Array.Empty<BapEnvironment>().AsEnumerable();
                    newBapRowsAuto = Array.Empty<BapEnvironment>().AsEnumerable();
                }
                else
                {
                    // Which of the undeleted rows are auto rows that
                    // already existed.
                    prevBapRowsAuto = from r in incidBapRowsUndel
                                      join pot in mandatoryBap on r.bap_habitat equals pot
                                      where _incidCurrentRow.incid != null && r.incid == _incidCurrentRow.incid
                                      select new BapEnvironment(false, false, r);

                    // Which of the undeleted rows were previously user added rows but should now be
                    // promoted to auto rows as a result of changes to the primary/secondary codes.
                    newBapRowsAuto = from r in incidBapRowsUndel
                                     join pot in mandatoryBap on r.bap_habitat equals pot
                                     where !prevBapRowsAuto.Any(p => p.Bap_habitat == r.bap_habitat)
                                     select new BapEnvironment(false, false, r);
                }

                // Determine if there are any potential BAP rows that should be added as a result of
                // changes to the primary/secondary codes.
                // Materialize the query into a List so we can modify the objects.
                var potBap = (from p in mandatoryBap
                              where !prevBapRowsAuto.Any(a => a.Bap_habitat == p)
                              where !incidBapRowsUndel.Any(row => row.bap_habitat == p)
                              select new BapEnvironment(false, false, -1, Incid, p, null, null, null)).ToList();

                // Preserve quality values from existing uncommitted BAP rows (bap_id = -1)
                // that may have been entered by the user before a secondary habitat change.
                if (_incidBapRowsAuto != null)
                {
                    var uncommittedAuto = _incidBapRowsAuto.Where(be => be.Bap_id == -1).ToList();
                    foreach (BapEnvironment existingBe in uncommittedAuto)
                    {
                        var potBapRow = potBap.FirstOrDefault(be => be.Bap_habitat == existingBe.Bap_habitat);
                        if (potBapRow != null)
                        {
                            potBapRow.Quality_determination = existingBe.Quality_determination;
                            potBapRow.Quality_interpretation = existingBe.Quality_interpretation;
                            potBapRow.Interpretation_comments = existingBe.Interpretation_comments;
                        }
                    }
                }

                // Remove any existing handlers before assigning a new collection.
                if (_incidBapRowsAuto != null)
                {
                    foreach (BapEnvironment be in _incidBapRowsAuto)
                    {
                        be.DataChanged -= IncidBapRowsUser_DataChanged;
                    }
                }

                // Concatenate the previous auto rows, the newly promoted auto
                // rows and the potential BAP rows.
                _incidBapRowsAuto = new ObservableCollection<BapEnvironment>(
                    prevBapRowsAuto.Concat(newBapRowsAuto).Concat(potBap));
            }
            else if (incidBapRowsUndel != null)
            {
                // Remove any existing handlers before assigning a new collection.
                if (_incidBapRowsAuto != null)
                {
                    foreach (BapEnvironment be in _incidBapRowsAuto)
                    {
                        be.DataChanged -= IncidBapRowsUser_DataChanged;
                    }
                }

                // As there should be no primary BAP rows according to the primary/secondary codes
                // then the auto rows should be blank (because any undeleted rows must therefore now
                // be considered as user rows.
                _incidBapRowsAuto = [];
            }
            else if ((mandatoryBap != null) && (mandatoryBap.Any()))
            {
                // Remove any existing handlers before assigning a new collection.
                if (_incidBapRowsAuto != null)
                {
                    foreach (BapEnvironment be in _incidBapRowsAuto)
                    {
                        be.DataChanged -= IncidBapRowsUser_DataChanged;
                    }
                }

                // If there should be some primary BAP rows according to the primary/secondary
                // codes, but there are no existing undeleted rows, then all the primrary BAP codes
                // must become new auto rows.
                var newAutoRows = mandatoryBap.Select(p => new BapEnvironment(false, false, -1, Incid, p, null, null, null)).ToList();

                // Preserve quality values from existing uncommitted BAP rows (bap_id = -1)
                // that may have been entered by the user before a secondary habitat change.
                if (_incidBapRowsAuto != null)
                {
                    var uncommittedAuto = _incidBapRowsAuto.Where(be => be.Bap_id == -1).ToList();
                    foreach (BapEnvironment existingBe in uncommittedAuto)
                    {
                        var newAutoRow = newAutoRows.FirstOrDefault(be => be.Bap_habitat == existingBe.Bap_habitat);
                        if (newAutoRow != null)
                        {
                            newAutoRow.Quality_determination = existingBe.Quality_determination;
                            newAutoRow.Quality_interpretation = existingBe.Quality_interpretation;
                            newAutoRow.Interpretation_comments = existingBe.Interpretation_comments;
                        }
                    }
                }

                _incidBapRowsAuto = new ObservableCollection<BapEnvironment>(newAutoRows);
            }
            else
            {
                // Remove any existing handlers before assigning a new collection.
                if (_incidBapRowsAuto != null)
                {
                    foreach (BapEnvironment be in _incidBapRowsAuto)
                    {
                        be.DataChanged -= IncidBapRowsUser_DataChanged;
                    }
                }

                // There shouldn't be any primary BAP rows according to the primary/secondary
                // codes, and there are no existing undeleted rows, so there are
                // no auto rows.
                _incidBapRowsAuto = [];
            }

            // Track any changes to the auto rows collection.
            _incidBapRowsAuto.CollectionChanged += IncidBapRowsAuto_CollectionChanged;

            // Track when the auto data has been changed so that the apply button
            // will appear.
            foreach (BapEnvironment be in _incidBapRowsAuto)
            {
                be.DataChanged += IncidBapRowsAuto_DataChanged;
            }
            ;

            // Check if there are any errors in the auto BAP records to see
            // if the Priority tab label should be flagged as also in error.
            if (_incidBapRowsAuto != null && _incidBapRowsAuto.Count > 0)
            {
                int countInvalid = _incidBapRowsAuto.Count(be => !be.IsValid());
                if (countInvalid > 0)
                    AddToErrorList(_priorityErrors, "BapAuto");
                else
                    RemoveFromErrorList(_priorityErrors, "BapAuto");
            }
            else
                RemoveFromErrorList(_priorityErrors, "BapAuto");

            OnPropertyChanged(nameof(IncidBapHabitatsAuto));

            // If there are undeleted rows and there are some auto rows
            // then sort them out to determine which of the undeleted rows
            // are considered as user added.
            if ((incidBapRowsUndel != null) && (_incidBapRowsAuto != null))
            {
                List<BapEnvironment> prevBapRowsUser = null;
                // If there were no user added rows before then there
                // are no previous user added rows.
                if (_incidBapRowsUser == null)
                {
                    prevBapRowsUser = [];
                }
                else
                {
                    // If there were user added rows before then determine
                    // which of them have not been promoted to auto rows.
                    prevBapRowsUser = [.. (from r in _incidBapRowsUser
                                       where _incidCurrentRow.incid != null && r.Incid == _incidCurrentRow.incid
                                       where !_incidBapRowsAuto.Any(row => row.Bap_habitat == r.Bap_habitat)
                                       select r)];
                    prevBapRowsUser.ForEach(delegate (BapEnvironment be)
                    {
                        // Don't overwrite the determination quality value loaded from the
                        // database with 'Not present but close to definition' as other
                        // values may be valid and will be validated later.
                        //
                        //be.quality_determination = BapEnvironment.BAPDetQltyUserAdded;
                        be.BulkUpdateMode = IsBulkMode;
                    });
                }

                // Remove any existing handlers before assigning a new collection.
                if (_incidBapRowsUser != null)
                {
                    foreach (BapEnvironment be in _incidBapRowsUser)
                    {
                        be.DataChanged -= IncidBapRowsUser_DataChanged;
                    }
                }

                // Concatenate the previous user added rows with any remaining
                // undeleted rows that are not auto rows.
                _incidBapRowsUser = new ObservableCollection<BapEnvironment>(prevBapRowsUser.Concat(
                    from r in incidBapRowsUndel
                    where !_incidBapRowsAuto.Any(a => a.Bap_habitat == r.bap_habitat)
                    where !prevBapRowsUser.Any(p => p.Bap_habitat == r.bap_habitat)
                    select new BapEnvironment(IsBulkMode, true, r)));
            }
            // If thereare undeleted rows but no auto rows then all the
            // undeleted rows must be considered user added rows.
            else if (incidBapRowsUndel != null)
            {
                // Remove any existing handlers before assigning a new collection.
                if (_incidBapRowsUser != null)
                {
                    foreach (BapEnvironment be in _incidBapRowsUser)
                    {
                        be.DataChanged -= IncidBapRowsUser_DataChanged;
                    }
                }

                _incidBapRowsUser = new ObservableCollection<BapEnvironment>(
                   incidBapRowsUndel.Select(r => new BapEnvironment(IsBulkMode, true, r)));
            }
            else
            {
                // Remove any existing handlers before assigning a new collection.
                if (_incidBapRowsUser != null)
                {
                    foreach (BapEnvironment be in _incidBapRowsUser)
                    {
                        be.DataChanged -= IncidBapRowsUser_DataChanged;
                    }
                }

                // Otherwise there can't be any user added rows.
                _incidBapRowsUser = [];
            }

            // Track any changes to the user rows collection.
            _incidBapRowsUser.CollectionChanged += IncidBapRowsUser_CollectionChanged;

            // Track when the user data has been changed so that the apply button
            // will appear.
            foreach (BapEnvironment be in _incidBapRowsUser)
            {
                be.DataChanged += IncidBapRowsUser_DataChanged;
            }
            ;

            // Check if there are any errors in the user BAP records to see
            // if the Priority tab label should be flagged as also in error.
            if (_incidBapRowsUser != null && _incidBapRowsUser.Count > 0)
            {
                int countInvalid = _incidBapRowsUser.Count(be => !be.IsValid());
                if (countInvalid > 0)
                    AddToErrorList(_priorityErrors, "BapUser");
                else
                    RemoveFromErrorList(_priorityErrors, "BapUser");

                // Check if there are any duplicates between the primary and
                // secondary BAP records.
                if (_incidBapRowsAuto != null && _incidBapRowsAuto.Count > 0)
                {
                    List<string> beDups = [.. (from be in _incidBapRowsAuto.Concat(_incidBapRowsUser)
                                           group be by be.Bap_habitat into g
                                           where g.Count() > 1
                                           select g.Key)];

                    if (beDups.Count > 2)
                        AddToErrorList(_priorityErrors, "BapUserDup");
                    else
                        RemoveFromErrorList(_priorityErrors, "BapUserDup");
                }
            }
            else
                RemoveFromErrorList(_priorityErrors, "BapUser");

            OnPropertyChanged(nameof(IncidBapHabitatsUser));

            // Concatenate the auto rows and the user rows to become the new list
            // of BAP rows.
            BapEnvironment.BapEnvironmentList = _incidBapRowsAuto.Concat(_incidBapRowsUser);

            OnPropertyChanged(nameof(PriorityTabLabel));
        }

        /// <summary>
        /// Track when the BAP primary records have changed so that the apply
        /// button will appear.
        /// </summary>
        /// <param name="BapChanged">Indicates whether the BAP records have changed.</param>
        private void IncidBapRowsAuto_DataChanged(bool BapChanged)
        {
            Changed = true;

            // Check if there are any errors in the primary BAP records to see
            // if the Priority tab label should be flagged as also in error.
            if (_incidBapRowsAuto != null && _incidBapRowsAuto.Count > 0)
            {
                int countInvalid = _incidBapRowsAuto.Count(be => !be.IsValid());
                if (countInvalid > 0)
                    AddToErrorList(_priorityErrors, "BapAuto");
                else
                    RemoveFromErrorList(_priorityErrors, "BapAuto");
            }
            OnPropertyChanged(nameof(PriorityTabLabel));
        }

        /// <summary>
        /// Track when the BAP secondary records have changed so that the apply
        /// button will appear.
        /// </summary>
        /// <param name="BapChanged">Indicates whether the BAP records have changed.</param>
        private void IncidBapRowsUser_DataChanged(bool BapChanged)
        {
            Changed = true;

            // Check if there are any errors in the secondary BAP records to see
            // if the Priority tab label should be flagged as also in error.
            if (_incidBapRowsUser != null && _incidBapRowsUser.Count > 0)
            {
                int countInvalid = _incidBapRowsUser.Count(be => !be.IsValid());
                if (countInvalid > 0)
                    AddToErrorList(_priorityErrors, "BapUser");
                else
                    RemoveFromErrorList(_priorityErrors, "BapUser");

                // Check if there are any duplicates between the primary and
                // secondary BAP records.
                if (_incidBapRowsAuto != null && _incidBapRowsAuto.Count > 0)
                {
                    List<string> beDups = [.. (from be in _incidBapRowsAuto.Concat(_incidBapRowsUser)
                                           group be by be.Bap_habitat into g
                                           where g.Count() > 1
                                           select g.Key)];

                    if (beDups.Count > 2)
                        AddToErrorList(_priorityErrors, "BapUserDup");
                    else
                        RemoveFromErrorList(_priorityErrors, "BapUserDup");
                }
            }
            OnPropertyChanged(nameof(PriorityTabLabel));
        }

        /// <summary>
        /// Build a enumerable of the mandatory bap habitats
        /// based on the primary habitat and all the secondary habitats.
        /// </summary>
        /// <param name="primaryHabitat">The primary habitat.</param>
        /// <param name="secondaryHabitats">The secondary habitats.</param>
        /// <returns>An enumerable of the mandatory BAP habitats.</returns>
        internal IEnumerable<string> MandatoryBapEnvironments(string primaryHabitat, ObservableCollection<SecondaryHabitat> secondaryHabitats)
        {
            IEnumerable<string> primaryBap = null;
            IEnumerable<string> secondaryBap = null;
            string[] q = null;

            // Get the BAP habitats associated with the primary habitat
            if (!String.IsNullOrEmpty(primaryHabitat))
            {
                try
                {
                    // Enable multiple priority habitat types (from the same or different
                    // classifications) to be assigned
                    q = [.. (from pb in _lutPrimaryBapHabitat
                         where pb.code_primary == primaryHabitat
                         select pb.bap_habitat)];

                    // If any primary bap habitats have been found
                    primaryBap = null;
                    if ((q != null) && (q.Length != 0))
                        primaryBap = q;
                }
                catch (Exception ex)
                {
                    throw new Exception($"Failed to determine mandatory primary BAP habitats for primary habitat '{primaryHabitat}': {ex.Message}", ex);
                }
            }

            // Get the BAP habitats associated with all of the secondary habitats
            if (secondaryHabitats != null)
            {
                try
                {
                    q = [.. (from sb in _lutSecondaryBapHabitat
                         join s in secondaryHabitats on sb.code_secondary equals s.Secondary_habitat
                         select sb.bap_habitat)];

                    // If any secondary bap habitats have been found
                    secondaryBap = null;
                    if ((q != null) && (q.Length != 0))
                        secondaryBap = q;
                }
                catch (Exception ex)
                {
                    throw new Exception($"Failed to determine mandatory secondary BAP habitats: {ex.Message}", ex);
                }
            }

            IEnumerable<string> allBap = null;
            allBap = primaryBap != null ? secondaryBap != null ? primaryBap.Concat(secondaryBap) : primaryBap : secondaryBap;
            if (allBap != null)
                return allBap.Distinct();
            else
                return [];
        }

        /// <summary>
        /// Track when the BAP primary records have changed so that the apply
        /// button will appear.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void IncidBapRowsAuto_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(Error));

            // Track when the BAP primary records have changed so that the apply
            // button will appear.
            Changed = true;

            // Check if there are any errors in the primary BAP records to see
            // if the Priority tab label should be flagged as also in error.
            if (_incidBapRowsAuto != null && _incidBapRowsAuto.Count > 0)
            {
                int countInvalid = _incidBapRowsAuto.Count(be => !be.IsValid());
                if (countInvalid > 0)
                    AddToErrorList(_priorityErrors, "BapAuto");
                else
                    RemoveFromErrorList(_priorityErrors, "BapAuto");
            }
            OnPropertyChanged(nameof(PriorityTabLabel));
        }

        /// <summary>
        /// Track when the BAP secondary records have changed so that the apply
        /// button will appear.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void IncidBapRowsUser_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(Error));

            // Flag that the current record has changed so that the apply button will appear.
            Changed = true;

            // Check if there are any errors in the secondary BAP records to see
            // if the Priority tab label should be flagged as also in error.
            if (_incidBapRowsUser != null && _incidBapRowsUser.Count > 0)
            {
                int countInvalid = _incidBapRowsUser.Count(be => !be.IsValid());
                if (countInvalid > 0)
                    AddToErrorList(_priorityErrors, "BapUser");
                else
                    RemoveFromErrorList(_priorityErrors, "BapUser");

                // Check if there are any duplicates between the primary and
                // secondary BAP records.
                if (_incidBapRowsAuto != null && _incidBapRowsAuto.Count > 0)
                {
                    List<string> beDups = [.. (from be in _incidBapRowsAuto.Concat(_incidBapRowsUser)
                                           group be by be.Bap_habitat into g
                                           where g.Count() > 1
                                           select g.Key)];

                    if (beDups.Count > 2)
                        AddToErrorList(_priorityErrors, "BapUserDup");
                    else
                        RemoveFromErrorList(_priorityErrors, "BapUserDup");
                }
            }
            else
            {
                RemoveFromErrorList(_priorityErrors, "BapUser");
            }

            OnPropertyChanged(nameof(PriorityTabLabel));

            // Track when the BAP secondary records have changed so that the apply button will appear.
            foreach (BapEnvironment be in _incidBapRowsUser)
            {
                if (be == null)
                    be.DataChanged -= IncidBapRowsUser_DataChanged;
                else if (be.Bap_id == -1)
                    be.DataChanged += IncidBapRowsUser_DataChanged;
            }
        }

        #endregion Priority Habitat Logic

        #region Condition Logic

        /// <summary>
        /// Check if there are any valid condition rows.
        /// </summary>
        /// <returns><c>true</c> if there are valid condition rows; otherwise, <c>false</c>.</returns>
        private bool CheckCondition()
        {
            if ((_hluDS == null) || (_hluTableAdapterMgr == null))
                return false;

            if (IsBulkMode)
                return true;

            if (_incidConditionRows == null)
            {
                HluDataSet.incid_conditionDataTable incidConditionTable = _hluDS.incid_condition;
                _incidConditionRows = GetIncidChildRowsDb([Incid],
                    _hluTableAdapterMgr.incid_conditionTableAdapter, ref incidConditionTable);
            }

            return _incidConditionRows != null;
        }

        /// <summary>
        /// Updates the incid condition row.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="rowNumber">The row number.</param>
        /// <param name="columnOrdinal">The column ordinal.</param>
        /// <param name="newValue">The new value.</param>
        private void UpdateIncidConditionRow<T>(int rowNumber, int columnOrdinal, T newValue)
        {
            try
            {
                if (_incidConditionRows == null)
                    return;

                // If the row is blank
                if (_incidConditionRows[rowNumber] == null)
                {
                    if ((columnOrdinal == HluDataset.incid_condition.conditionColumn.Ordinal) && newValue != null)
                    {
                        // Set the row id
                        HluDataSet.incid_conditionRow newRow = IncidConditionTable.Newincid_conditionRow();
                        newRow.incid_condition_id = NextIncidConditionId;
                        if (IsNotBulkMode)
                            newRow.incid = IncidCurrentRow.incid;
                        _incidConditionRows[rowNumber] = newRow;
                    }
                    else
                    {
                        return;
                    }
                }
                // If the new condition is null
                else if ((columnOrdinal == HluDataset.incid_condition.conditionColumn.Ordinal) && (newValue == null))
                {
                    // Delete the row unless during a bulk update
                    if (IsNotBulkMode)
                    {
                        if (_incidConditionRows[rowNumber].RowState != DataRowState.Detached)
                            _incidConditionRows[rowNumber].Delete();
                        _incidConditionRows[rowNumber] = null;
                    }
                    else
                    {
                        _incidConditionRows[rowNumber] = IncidConditionTable.Newincid_conditionRow();
                        IncidConditionRows[rowNumber].incid_condition_id = rowNumber;
                        IncidConditionRows[rowNumber].condition = null;
                        IncidConditionRows[rowNumber].incid = RecIDs.CurrentIncid;
                    }
                    return;
                }

                // Update the date columns
                if ((columnOrdinal == HluDataset.incid_condition.condition_date_startColumn.Ordinal) ||
                    (columnOrdinal == HluDataset.incid_condition.condition_date_endColumn.Ordinal))
                {
                    if (newValue is Date.VagueDateInstance vd)
                    {
                        _incidConditionRows[rowNumber].condition_date_start = vd.StartDate;
                        _incidConditionRows[rowNumber].condition_date_end = vd.EndDate;
                        _incidConditionRows[rowNumber].condition_date_type = vd.DateType;
                    }
                    else
                    {
                        _incidConditionRows[rowNumber].condition_date_start = VagueDate.DateUnknown;
                        _incidConditionRows[rowNumber].condition_date_end = VagueDate.DateUnknown;
                        _incidConditionRows[rowNumber].condition_date_type = null;
                    }
                }
                // Update all other columns if they have changed
                else if ((((_incidConditionRows[rowNumber].IsNull(columnOrdinal) ^ (newValue == null)) ||
                    ((!_incidConditionRows[rowNumber].IsNull(columnOrdinal) && (newValue != null)))) &&
                    !_incidConditionRows[rowNumber][columnOrdinal].Equals(newValue)))
                {
                    _incidConditionRows[rowNumber][columnOrdinal] = newValue;
                }

                if ((_incidConditionRows[rowNumber].RowState == DataRowState.Detached) &&
                    IsCompleteRow(_incidConditionRows[rowNumber]))
                {
                    IncidConditionTable.Addincid_conditionRow(_incidConditionRows[rowNumber]);
                }
            }
            catch { }
        }

        #endregion Condition Logic

        #region Sources Logic

        /// <summary>
        /// Checks if there are any valid source rows.
        /// </summary>
        /// <returns>True if there are valid source rows; otherwise, false.</returns>
        private bool CheckSources()
        {
            if ((_hluDS == null) || (_hluTableAdapterMgr == null))
                return false;

            // In Bulk Update / OSMM Bulk Update mode the current row is a detached
            // placeholder row whose incid column is never populated, so it must be
            // checked before (not after) the incid null-check below, otherwise the
            // source fields would always be treated as invalid/disabled.
            if (IsBulkMode)
                return true;

            // Use IncidCurrentRow directly to avoid triggering the logged Incid property getter.
            if ((IncidCurrentRow == null) || IncidCurrentRow.IsNull(HluDataset.incid.incidColumn))
                return false;

            if (_incidSourcesRows == null)
            {
                string incid = IncidCurrentRow.incid;
                HluDataSet.incid_sourcesDataTable incidSourcesTable = _hluDS.incid_sources;
                _incidSourcesRows = GetIncidChildRowsDb([incid],
                    _hluTableAdapterMgr.incid_sourcesTableAdapter, ref incidSourcesTable);
            }
            return _incidSourcesRows != null;
        }

        /// <summary>
        /// Returns the default date for a given source.
        /// </summary>
        /// <param name="currentDate">The current date.</param>
        /// <param name="sourceID">The source identifier.</param>
        /// <returns>The default date for the specified source, or the current date if no default is found.</returns>
        public Date.VagueDateInstance DefaultSourceDate(Date.VagueDateInstance currentDate, Nullable<int> sourceID)
        {
            if ((HluDataset == null) || (HluDataset.lut_sources == null))
                return currentDate;

            EnumerableRowCollection<HluDataSet.lut_sourcesRow> rows =
                HluDataset.lut_sources.Where(r => r.source_id == sourceID &&
                    !r.IsNull(HluDataset.lut_sources.source_date_defaultColumn));

            if (rows.Any())
            {
                string defaultDate;
                string dateType = VagueDate.GetType(rows.ElementAt(0).source_date_default, out defaultDate);
                int startDate = VagueDate.ToTimeSpanDays(defaultDate, dateType, DateType.Start);
                int endDate = VagueDate.ToTimeSpanDays(defaultDate, dateType, DateType.End);
                return new Date.VagueDateInstance(startDate, endDate, dateType);
            }

            return currentDate;
        }

        /// <summary>
        /// Updates the incid sources row.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="rowNumber">The row number.</param>
        /// <param name="columnOrdinal">The column ordinal.</param>
        /// <param name="newValue">The new value.</param>
        private void UpdateIncidSourcesRow<T>(int rowNumber, int columnOrdinal, T newValue)
        {
            try
            {
                if (_incidSourcesRows == null)
                    return;

                // If the row is blank
                if (_incidSourcesRows[rowNumber] == null)
                {
                    if (columnOrdinal == HluDataset.incid_sources.source_idColumn.Ordinal)
                    {
                        // Set the row id
                        HluDataSet.incid_sourcesRow newRow = IncidSourcesTable.Newincid_sourcesRow();
                        newRow.incid_source_id = NextIncidSourcesId;
                        newRow.incid = IncidCurrentRow.incid;
                        newRow.sort_order = rowNumber + 1;
                        _incidSourcesRows[rowNumber] = newRow;
                    }
                    else
                    {
                        return;
                    }
                }
                // If the new source_id is null
                else if ((columnOrdinal == HluDataset.incid_sources.source_idColumn.Ordinal) && (newValue == null))
                {
                    // Delete the row unless during a bulk update
                    if (IsNotBulkMode)
                    {
                        if (_incidSourcesRows[rowNumber].RowState != DataRowState.Detached)
                            _incidSourcesRows[rowNumber].Delete();
                        _incidSourcesRows[rowNumber] = null;
                    }
                    else
                    {
                        _incidSourcesRows[rowNumber] = IncidSourcesTable.Newincid_sourcesRow();
                        IncidSourcesRows[rowNumber].incid_source_id = rowNumber;
                        IncidSourcesRows[rowNumber].source_id = Int32.MinValue;
                        IncidSourcesRows[rowNumber].incid = RecIDs.CurrentIncid;
                    }
                    return;
                }

                // Update the date columns
                if ((columnOrdinal == HluDataset.incid_sources.source_date_startColumn.Ordinal) ||
                    (columnOrdinal == HluDataset.incid_sources.source_date_endColumn.Ordinal))
                {
                    if (newValue is Date.VagueDateInstance vd)
                    {
                        _incidSourcesRows[rowNumber].source_date_start = vd.StartDate;
                        _incidSourcesRows[rowNumber].source_date_end = vd.EndDate;
                        _incidSourcesRows[rowNumber].source_date_type = vd.DateType;
                    }
                    else
                    {
                        _incidSourcesRows[rowNumber].source_date_start = VagueDate.DateUnknown;
                        _incidSourcesRows[rowNumber].source_date_end = VagueDate.DateUnknown;
                        _incidSourcesRows[rowNumber].source_date_type = null;
                    }
                }
                // Update all other columns if they have changed
                else if ((((_incidSourcesRows[rowNumber].IsNull(columnOrdinal) ^ (newValue == null)) ||
                    ((!_incidSourcesRows[rowNumber].IsNull(columnOrdinal) && (newValue != null)))) &&
                    !_incidSourcesRows[rowNumber][columnOrdinal].Equals(newValue)))
                {
                    _incidSourcesRows[rowNumber][columnOrdinal] = newValue;
                }

                // If updating the source_id get the default date
                if (columnOrdinal == HluDataset.incid_sources.source_idColumn.Ordinal)
                {
                    try
                    {
                        HluDataSet.lut_sourcesRow lutRow =
                            HluDataset.lut_sources.Single(r => r.source_id == _incidSourcesRows[rowNumber].source_id);
                        if (!String.IsNullOrEmpty(lutRow.source_date_default))
                        {
                            string defaultDateString;
                            string formatString = VagueDate.GetType(lutRow.source_date_default, out defaultDateString);
                            int defaultStartDate = VagueDate.ToTimeSpanDays(defaultDateString,
                                formatString, DateType.Start);
                            int defaultEndDate = VagueDate.ToTimeSpanDays(defaultDateString,
                                formatString, DateType.End);
                            _incidSourcesRows[rowNumber].source_date_start = defaultStartDate;
                            _incidSourcesRows[rowNumber].source_date_end = defaultEndDate;
                        }
                    }
                    catch { }
                }

                if ((_incidSourcesRows[rowNumber].RowState == DataRowState.Detached) &&
                    IsCompleteRow(_incidSourcesRows[rowNumber]))
                {
                    _incidSourcesRows[rowNumber].sort_order = rowNumber + 1;
                    IncidSourcesTable.Addincid_sourcesRow(_incidSourcesRows[rowNumber]);
                }
            }
            catch { }
        }

        #endregion Sources Logic

        #region Incid MM Polygons Operations

        /// <summary>
        /// Populates the specified incid_mm_polygons data table with rows that match the provided filter conditions.
        /// </summary>
        /// <remarks>If the whereClause parameter is null or empty, the method does not modify the table.
        /// The method initializes the table adapter if it has not been created.</remarks>
        /// <param name="whereClause">A list of filter conditions used to select rows from the incid_mm_polygons table. Must not be null or empty
        /// to perform the operation.</param>
        /// <param name="table">A reference to the incid_mm_polygons data table to be filled with the filtered rows.</param>
        internal void GetIncidMMPolygonRows(List<List<SqlFilterCondition>> whereClause,
            ref HluDataSet.incid_mm_polygonsDataTable table)
        {
            if ((whereClause != null) && (whereClause.Count > 0))
            {
                _hluTableAdapterMgr.incid_mm_polygonsTableAdapter ??=
                        new HluTableAdapter<HluDataSet.incid_mm_polygonsDataTable,
                            HluDataSet.incid_mm_polygonsRow>(_db);

                _hluTableAdapterMgr.incid_mm_polygonsTableAdapter.Fill(table, whereClause);
            }
        }

        /// <summary>
        /// Populates the specified incid_mm_linesDataTable with rows that match the provided filter conditions.
        /// </summary>
        /// <param name="whereClause">A collection of filter conditions used to select which rows are retrieved.</param>
        /// <param name="table">A reference to the incid_mm_linesDataTable that will be filled with the matching rows.</param>
        internal void GetIncidMMLineRows(List<List<SqlFilterCondition>> whereClause,
            ref HluDataSet.incid_mm_linesDataTable table)
        {
            if ((whereClause != null) && (whereClause.Count > 0))
            {
                _hluTableAdapterMgr.incid_mm_linesTableAdapter ??=
                        new HluTableAdapter<HluDataSet.incid_mm_linesDataTable,
                            HluDataSet.incid_mm_linesRow>(_db);

                _hluTableAdapterMgr.incid_mm_linesTableAdapter.Fill(table, whereClause);
            }
        }

        /// <summary>
        /// Populates the specified incid_mm_pointsDataTable with rows that match the provided filter conditions.
        /// </summary>
        /// <param name="whereClause">A collection of filter conditions used to select which rows are retrieved.</param>
        /// <param name="table">A reference to the incid_mm_pointsDataTable that will be filled with the matching rows.</param>
        internal void GetIncidMMPointRows(List<List<SqlFilterCondition>> whereClause,
            ref HluDataSet.incid_mm_pointsDataTable table)
        {
            if ((whereClause != null) && (whereClause.Count > 0))
            {
                _hluTableAdapterMgr.incid_mm_pointsTableAdapter ??=
                        new HluTableAdapter<HluDataSet.incid_mm_pointsDataTable,
                            HluDataSet.incid_mm_pointsRow>(_db);

                _hluTableAdapterMgr.incid_mm_pointsTableAdapter.Fill(table, whereClause);
            }
        }

        /// <summary>
        /// Populates the specified incid_osmm_updatesDataTable with rows that match the provided filter conditions.
        /// </summary>
        /// <remarks>If no filter conditions are provided, the method does not modify the data table. The
        /// method only operates when at least one filter group is specified. Returns false if no rows were found.</remarks>
        /// <param name="whereClause">A collection of filter conditions used to select which rows are retrieved. Each inner list represents a
        /// group of conditions combined with logical AND; multiple groups are combined with logical OR. Cannot be null
        /// or empty.</param>
        /// <param name="table">A reference to the incid_osmm_updatesDataTable that will be filled with the matching rows. Must be a valid,
        /// initialized data table.</param>
        /// <returns>True if rows were found and loaded; false if no rows match the filter conditions.</returns>
        internal bool GetIncidOSMMUpdatesRows(List<List<SqlFilterCondition>> whereClause,
            ref HluDataSet.incid_osmm_updatesDataTable table)
        {
            if ((whereClause != null) && (whereClause.Count > 0))
            {
                _hluTableAdapterMgr.incid_osmm_updatesTableAdapter ??=
                        new HluTableAdapter<HluDataSet.incid_osmm_updatesDataTable,
                            HluDataSet.incid_osmm_updatesRow>(_db);

                try
                {
                    int rowCount = _hluTableAdapterMgr.incid_osmm_updatesTableAdapter.Fill(table, whereClause);
                    return rowCount > 0;
                }
                catch
                {
                    // If Fill fails (e.g., no rows found or database error), return false
                    return false;
                }
            }
            return false;
        }

        #endregion Incid MM Polygons Operations

        #region OSMM Updates Operation

        /// <summary>
        /// Queries the database OSMM updates <see cref="AnyOSMMUpdates"/>.
        /// <paramref name="cancellationToken"/>
        /// </summary>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        internal async Task CheckAnyOSMMUpdatesAsync(CancellationToken cancellationToken = default)
        {
            // Skip the database query if the result is still valid for the current site
            // (the count is per SiteID, which changes with the active layer geometry type).
            string siteId = _recIDs?.SiteID?.ToString();
            if (!_osmmUpdatesCheckDirty && _anyOSMMUpdates != null &&
                string.Equals(_osmmUpdatesCheckedSiteID, siteId, StringComparison.Ordinal))
                return;

            // Count the number of OSMM updates.
            int rowCount = await CountOSMMUpdatesAsync(cancellationToken).ConfigureAwait(false);

            // Set the property to true if there are any, and false otherwise.
            _anyOSMMUpdates = rowCount > 0;
            _osmmUpdatesCheckedSiteID = siteId;
            _osmmUpdatesCheckDirty = false;
            OnPropertyChanged(nameof(AnyOSMMUpdates));
        }

        /// <summary>
        /// Marks the cached <see cref="AnyOSMMUpdates"/> result as stale so that the next call to
        /// <see cref="CheckAnyOSMMUpdatesAsync"/> re-queries the database. Call this after any
        /// operation that adds or removes rows in the OSMM updates table (e.g. bulk load/unload).
        /// </summary>
        internal void InvalidateOSMMUpdatesCheck()
        {
            _osmmUpdatesCheckDirty = true;
        }

        /// <summary>
        /// Counts incid OSMM updates in the database for the current site ID.
        /// </summary>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation. The task result contains the count of OSMM updates.</returns>
        internal async Task<int> CountOSMMUpdatesAsync(CancellationToken cancellationToken = default)
        {
            object result = await _db.ExecuteScalarAsync(String.Format(
                "SELECT COUNT(*) FROM {0} WHERE {1} LIKE {2}",
                _db.QualifyTableName(_hluDS.incid_osmm_updates.TableName),
                _db.QuoteIdentifier(_hluDS.incid_osmm_updates.incidColumn.ColumnName),
                _db.QuoteValue(_recIDs.SiteID + ":%")),
                _db.Connection.ConnectionTimeout,
                CommandType.Text,
                cancellationToken);

            // COUNT(*) can come back as int or long depending on provider.
            return Convert.ToInt32(result, CultureInfo.InvariantCulture);
        }

        #endregion OSMM Updates Operation

        #region Filter by Incid Operation

        /// <summary>
        /// Select the required incid.
        /// </summary>
        /// <param name="queryIncid">The query incid.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public async Task FilterByIncidAsync(String queryIncid)
        {
            // Check inputs
            if (String.IsNullOrEmpty(queryIncid))
                return;

            try
            {
                // Clear any existing GIS messages
                ClearMessage(category: MessageCategory.GIS);

                ChangeCursor(Cursors.Wait, "Validating query ...");

                // Select only the incid database table to use in the query.
                List<DataTable> whereTables = [];
                whereTables.Add(IncidTable);

                // Replace any connection type specific qualifiers and delimiters.
                string newWhereClause = null;

                // Ensure predicted count of toids/fragment selected works with
                // any query.
                string sqlWhereClause = String.Format("[incid].incid = '{0}'", queryIncid);

                newWhereClause = ReplaceStringQualifiers(sqlWhereClause);

                // Create a selection DataTable of PK values of IncidTable.
                _incidSelection = _db.SqlSelect(
                    true,
                    IncidTable.PrimaryKey,
                    whereTables,
                    newWhereClause);

                // Add null check here - if no results found, ensure proper cleanup
                if (_incidSelection == null || _incidSelection.Rows.Count == 0)
                {
                    // No results found - clear state and exit early
                    _incidSelection = null;
                    _incidsSelectedMap = null;
                    _incidSelectionWhereClause = null;
                    _filteredByMap = false;

                    // Reset the cursor back to normal
                    ChangeCursor(Cursors.Arrow);

                    // Inform the user that no records were found
                    ShowInfo("Record not found in database.", MessageCategory.Database);

                    return;
                }

                // Get a list of all the incids in the selection.
                // Force immediate execution with collection expression to avoid deferred execution issues.
                _incidsSelectedMap = [.. _incidSelection.AsEnumerable()
                    .GroupBy(r => r.Field<string>(_incidSelection.Columns[0].ColumnName))
                    .Select(g => g.Key)
                    .OrderBy(s => s)];

                // Retrospectively set the where clause to match the list
                // of selected incids (for possible use later).
                _incidSelectionWhereClause = ViewModelWindowMainHelpers.IncidSelectionToWhereClause(
                    IncidPageSize, IncidTable.incidColumn.Ordinal, IncidTable, _incidsSelectedMap);

                // Backup the current selection (filter).
                DataTable incidSelectionBackup = _incidSelection;

                // If there are any records in the selection (and the tool is
                // not currently in Bulk Update mode).
                if (IsFiltered)
                {
                    ChangeCursor(Cursors.Wait, "Counting expected features ...");

                    // Find the expected number of features to be selected in GIS.
                    _selectedFragsInDBCount = ExpectedSelectionFeatures(whereTables, newWhereClause);

                    // Store the number of incids found in the database
                    _selectedIncidsInDBCount = _incidSelection != null ? _incidSelection.Rows.Count : 0;

                    ChangeCursor(Cursors.Wait, "Applying filter ...");

                    // Select the required incid(s) in GIS.
                    if (await PerformGisSelectionAsync(true, _selectedFragsInDBCount, _selectedIncidsInDBCount))
                    {
                        // Analyse the results of the GIS selection by counting the number of
                        // incids, toids and fragments selected.
                        AnalyzeGisSelectionSet(true);

                        // Indicate the selection didn't come from the map.
                        _filteredByMap = false;

                        // Set the filter back to the first incid.
                        await SetFilterAsync();

                        // Reset the cursor back to normal.
                        ChangeCursor(Cursors.Arrow);

                        // Check if the GIS and database are in sync.
                        if ((_currentIncidToidsInGISCount > _currentIncidToidsInDBCount) ||
                            (_currentIncidFragsInGISCount > _currentIncidFragsInDBCount))
                        {
                            if (_currentIncidFragsInGISCount == 1)
                                ShowWarning("Selected feature not found in database.", MessageCategory.Database);
                            else
                                ShowWarning("Not all selected features found in database.", MessageCategory.Database);
                        }
                        // Check if the counts returned are less than those expected.
                        else if (_currentIncidFragsInGISCount < _selectedFragsInDBCount)
                        {
                            ShowWarning("Not all selected features found in active layer.", MessageCategory.GIS);
                        }
                    }
                    else
                    {
                        // Restore the previous selection (filter).
                        //_incidSelection = incidSelectionBackup;

                        // Clear the selection (filter).
                        _incidSelection = null;

                        // Indicate the selection didn't come from the map.
                        _filteredByMap = false;

                        // Set the filter back to the first incid.
                        await SetFilterAsync();

                        // Reset the cursor back to normal.
                        ChangeCursor(Cursors.Arrow);

                        // Inform the user that no map features were found.
                        ShowInfo("Map feature not found in active layer.", MessageCategory.GIS);
                    }
                }
                else
                {
                    // Restore the previous selection (filter).
                    //_incidSelection = incidSelectionBackup;

                    // Clear the selection (filter).
                    _incidSelection = null;

                    // Indicate the selection didn't come from the map.
                    _filteredByMap = false;

                    // Set the filter back to the first incid.
                    await SetFilterAsync();

                    // Reset the cursor back to normal
                    ChangeCursor(Cursors.Arrow);

                    // Inform the user that the record was not found
                    ShowInfo("Record not found in database.", MessageCategory.GIS);
                }
            }
            catch (Exception ex)
            {
                _incidSelection = null;

                // Reset the cursor back to normal.
                ChangeCursor(Cursors.Arrow);

                MessageBox.Show(ex.Message, "HLU: Apply Query",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                // Refreshes the status-related properties and notifies listeners of property changes.
                RefreshStatus();
            }
        }

        #endregion Filter by Incid Operation

        #region OSMM Filter Operation

        /// <summary>
        /// Applies the OSMM updates filter.
        /// </summary>
        /// <param name="processFlag">The process flag.</param>
        /// <param name="spatialFlag">The spatial flag.</param>
        /// <param name="changeFlag">The change flag.</param>
        /// <param name="status">The status.</param>
        /// <param name="selectInGIS">if set to <c>true</c> select the filtered records in GIS.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public async Task ApplyOSMMUpdatesFilterAsync(string processFlag, string spatialFlag, string changeFlag, string status, bool selectInGIS)
        {
            try
            {
                ChangeCursor(Cursors.Wait, "Validating query ...");

                // Select only the incid_osmm_updates database table to use in the query.
                List<DataTable> whereTables = [];
                whereTables.Add(IncidOSMMUpdatesTable);

                // Always filter out applied updates, and constrain to the active layer's SiteID prefix.
                string sqlWhereClause;
                sqlWhereClause = $"[incid_osmm_updates].incid LIKE '{_recIDs.SiteID}:%' AND [incid_osmm_updates].status <> -1";

                // Add any other filter criteria.
                if (processFlag != null && processFlag != _codeAny)
                    sqlWhereClause = String.Format("{0} AND [incid_osmm_updates].process_flag = {1}", sqlWhereClause, processFlag);

                if (spatialFlag != null && spatialFlag != _codeAny)
                    sqlWhereClause = String.Format("{0} AND [incid_osmm_updates].spatial_flag = '{1}'", sqlWhereClause, spatialFlag);

                if (changeFlag != null && changeFlag != _codeAny)
                    sqlWhereClause = String.Format("{0} AND [incid_osmm_updates].change_flag = '{1}'", sqlWhereClause, changeFlag);

                if (status != null && status != _codeAny)
                {
                    int newStatus = status switch
                    {
                        "Rejected" => -99,
                        "Ignored" => -2,
                        "Applied" => -1,
                        "Pending" => 0,
                        "Proposed" => 1,
                        _ => -999
                    };

                    if (newStatus == 1)
                        sqlWhereClause = String.Format("{0} AND [incid_osmm_updates].status > 0", sqlWhereClause);
                    else
                        sqlWhereClause = String.Format("{0} AND [incid_osmm_updates].status = {1}", sqlWhereClause, newStatus);
                }

                // Don't show pending or applied updates when no status filter is applied
                if (status == null || status == _codeAny)
                    sqlWhereClause = String.Format("{0} AND [incid_osmm_updates].status <> 0  AND [incid_osmm_updates].status <> -1", sqlWhereClause);

                // Replace any connection type specific qualifiers and delimiters.
                string newWhereClause = null;
                newWhereClause = ReplaceStringQualifiers(sqlWhereClause);

                // Store the where clause for updating the OSMM updates later.
                _osmmUpdateWhereClause = newWhereClause;

                // Create a selection DataTable of PK values of IncidTable.
                _incidSelection = _db.SqlSelect(
                    true,
                    IncidTable.PrimaryKey,
                    whereTables,
                    newWhereClause);

                // Add null check here - if no results found, ensure proper cleanup
                if (_incidSelection == null || _incidSelection.Rows.Count == 0)
                {
                    // No results found - clear state and exit early
                    _incidSelection = null;
                    _incidsSelectedMap = null;
                    _incidSelectionWhereClause = null;
                    _filteredByMap = false;
                    _osmmUpdateWhereClause = null;

                    // Reset the cursor back to normal
                    ChangeCursor(Cursors.Arrow);

                    // Inform the user that no records were found (only if caller requested GIS selection)
                    if (selectInGIS)
                        ShowInfo("No records found in database.", MessageCategory.Database);

                    return;
                }

                // Get a list of all the incids in the selection.
                // Force immediate execution with collection expression to avoid deferred execution issues.
                _incidsSelectedMap = [.. _incidSelection.AsEnumerable()
                    .GroupBy(r => r.Field<string>(_incidSelection.Columns[0].ColumnName))
                    .Select(g => g.Key)
                    .OrderBy(s => s)];

                // Retrospectively set the where clause to match the list
                // of selected incids (for possible use later).
                _incidSelectionWhereClause = ViewModelWindowMainHelpers.IncidSelectionToWhereClause(
                    IncidPageSize, IncidTable.incidColumn.Ordinal, IncidTable, _incidsSelectedMap);

                // Backup the current selection (filter).
                DataTable incidSelectionBackup = _incidSelection;

                // If there are any records in the selection (and the tool is not currently in bulk
                // Bulk Update mode), and the caller has requested to select the records in GIS.
                if (IsFiltered && selectInGIS)
                {
                    ChangeCursor(Cursors.Wait, "Counting expected features ...");

                    // Find the expected number of features to be selected in GIS.
                    _selectedFragsInDBCount = ExpectedSelectionFeatures(whereTables, newWhereClause);

                    // Store the number of incids found in the database
                    _selectedIncidsInDBCount = _incidSelection != null ? _incidSelection.Rows.Count : 0;

                    ChangeCursor(Cursors.Wait, "Applying filter ...");

                    // Select the required incid(s) in GIS.
                    if (await PerformGisSelectionAsync(true, _selectedFragsInDBCount, _selectedIncidsInDBCount))
                    {
                        // Analyse the results, set the filter and reset the cursor AFTER
                        // returning from performing the GIS selection so that other calls
                        // to the PerformGisSelection method can control if/when these things
                        // are done.
                        //
                        // Analyse the results of the GIS selection by counting the number of
                        // incids, toids and fragments selected.
                        AnalyzeGisSelectionSet(true);

                        // Indicate the selection didn't come from the map.
                        _filteredByMap = false;

                        if (IsNotOsmmBulkMode)
                        {
                            // Indicate there are more OSMM updates to review.
                            _osmmUpdatesEmpty = false;

                            // Set the filter to the first incid.
                            await SetFilterAsync();

                            OnPropertyChanged(nameof(CanOSMMAccept));
                            OnPropertyChanged(nameof(CanOSMMSkip));

                            // RelayCommand.CanExecuteChanged is wired to CommandManager.RequerySuggested,
                            // so explicitly invalidate to ensure the buttons re-evaluate CanExecute
                            // immediately without waiting for a UI interaction.
                            CommandManager.InvalidateRequerySuggested();
                        }

                        // Refresh all the controls
                        RefreshAll();

                        // Reset the cursor back to normal.
                        ChangeCursor(Cursors.Arrow);
                    }
                    else
                    {
                        if (IsNotOsmmBulkMode)
                        {
                            // Clear the selection (filter).
                            _incidSelection = null;

                            // Indicate the selection didn't come from the map.
                            _filteredByMap = false;

                            // Indicate there are no more OSMM updates to review.
                            if (IsNotOsmmBulkMode)
                                _osmmUpdatesEmpty = true;

                            // Clear all the form fields (except the habitat class
                            // and habitat type).
                            ClearForm();

                            // Clear the map selection.
                            await _gisApp.ClearMapSelectionAsync();

                            // Reset the map counters
                            _selectedIncidsInGISCount = 0;
                            _selectedToidsInGISCount = 0;
                            _selectedFragsInGISCount = 0;
                            _selectedFeaturesInGISCount = 0;

                            // Refresh all the controls
                            RefreshAll();
                        }

                        // Reset the cursor back to normal.
                        ChangeCursor(Cursors.Arrow);

                        // Inform the user that no map features were found.
                        ShowInfo("No map features found in active layer.", MessageCategory.GIS);
                    }
                }
                else
                {
                    if (IsNotOsmmBulkMode)
                    {
                        // Clear the selection (filter).
                        _incidSelection = null;

                        // Indicate the selection didn't come from the map.
                        _filteredByMap = false;

                        // Indicate there are no more OSMM updates to review.
                        _osmmUpdatesEmpty = true;

                        // Clear all the form fields (except the habitat class
                        // and habitat type).
                        ClearForm();

                        // Clear the map selection.
                        await _gisApp.ClearMapSelectionAsync();

                        // Reset the map counters
                        _selectedIncidsInGISCount = 0;
                        _selectedToidsInGISCount = 0;
                        _selectedFragsInGISCount = 0;
                        _selectedFeaturesInGISCount = 0;

                        // Refresh all the controls
                        RefreshAll();
                    }
                    else
                    {
                        // Restore the previous selection (filter).
                        _incidSelection = incidSelectionBackup;
                    }

                    // Reset the cursor back to normal.
                    ChangeCursor(Cursors.Arrow);

                    // Warn the user that no records were found (if the caller has requested to
                    // select the records in GIS).
                    if (selectInGIS)
                        ShowInfo("No records found in database.", MessageCategory.Database);
                }
            }
            catch (Exception ex)
            {
                _incidSelection = null;

                // Reset the cursor back to normal.
                ChangeCursor(Cursors.Arrow);

                MessageBox.Show(ex.Message, "HLU: Apply Query",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                // Refreshes the status-related properties and notifies listeners of property changes.
                RefreshStatus();
            }
        }

        #endregion OSMM Filter Operation

        #region Clear Filter Operation

        /// <summary>
        /// Clears any active incid filter and optionally moves to the first incid in the index.
        /// </summary>
        /// <param name="resetRowIndex">If set to <c>true</c> the first incid in the index is loaded.</param>
        /// <param name="showWarning">If set to <c>true</c> a warning message is displayed if the record is not found.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public async Task ClearFilterAsync(bool resetRowIndex, bool showWarning = false)
        {
            // Reset the OSMM Updates filter when in OSMM Review mode.
            if (IsOsmmReviewMode)
            {
                await ApplyOSMMUpdatesFilterAsync(null, null, null, null, false);
                return;
            }

            ChangeCursor(Cursors.Wait, "Clearing filter ...");

            try
            {
                _incidSelection = null;
                _incidSelectionWhereClause = null;
                _gisSelection = null;
                _selectedIncidsInDBCount = 0;
                _selectedFragsInDBCount = 0;
                _selectedIncidsInGISCount = 0;
                _selectedToidsInGISCount = 0;
                _selectedFragsInGISCount = 0;
                _selectedFeaturesInGISCount = 0;
                _incidPageRowNoMax = -1;

                // Only move to the first incid in the index if required, to save
                // changing the index here and then again immediately after from
                // the calling method.
                if (resetRowIndex)
                {
                    _incidCurrentRowIndex = 1;
                }

                // Suggest the selection came from the map so that
                // the map doesn't auto zoom to the first incid.
                _filteredByMap = true;

                // Re-retrieve the current record (which includes counting the number of
                // toids and fragments for the current incid selected in the GIS and
                // in the database).
                if (resetRowIndex)
                    await MoveIncidCurrentRowIndexAsync(_incidCurrentRowIndex, showWarning);
                else
                    // Count the number of toids and fragments for the current incid
                    // selected in the GIS and in the database.
                    CountCurrentIncidFrags();

                // Indicate the selection didn't come from the map.
                _filteredByMap = false;

                // Refresh all the status type fields.
                RefreshStatus();
            }
            finally
            {
                // Reset the cursor back to normal.
                ChangeCursor(Cursors.Arrow);
            }
        }

        #endregion Clear Filter Operation

        #region Selection Analysis

        /// <summary>
        /// Count how many incids, toids and fragments are selected in GIS.
        /// </summary>
        /// <param name="updateIncidSelection">Indicates whether the Incid selection should be updated based on the GIS selection.</param>
        private void AnalyzeGisSelectionSet(bool updateIncidSelection)
        {
            // The GIS selection has just been (re-)analyzed, so clear the "changed" flag
            // that is set by OnMapSelectionChanged. Consumers can use this flag to avoid
            // re-querying the GIS selection unnecessarily.
            ClearGisSelectionChangedFlag();

            _selectedIncidsInGISCount = 0;
            _selectedToidsInGISCount = 0;
            _selectedFragsInGISCount = 0;
            _selectedFeaturesInGISCount = 0;

            if ((_gisSelection != null) && (_gisSelection.Rows.Count > 0))
            {
                switch (_gisSelection.Columns.Count)
                {
                    case 3:
                        // Get the unique fragments selected in GIS.
                        _fragsSelectedMap = from r in _gisSelection.AsEnumerable()
                                            group r by new
                                            {
                                                incid = r.IsNull(0) ? null : r.Field<string>(0),
                                                toid = r.IsNull(1) ? null : r.Field<string>(1),
                                                fragment = r.IsNull(2) ? null : r.Field<string>(2)
                                            }
                                                into g
                                            select g.Key.fragment;

                        // Count the number of fragments selected in GIS.
                        _selectedFragsInGISCount = _fragsSelectedMap.Count();

                        // Count the number of features selected in GIS.
                        _selectedFeaturesInGISCount = _gisSelection.Rows.Count;

                        goto case 2;
                    case 2:
                        // Get the unique toids selected in GIS.
                        _toidsSelectedMap = _gisSelection.AsEnumerable()
                            .GroupBy(r => r.IsNull(_gisIDColumns[1].ColumnName) ? null : r.Field<string>(_gisIDColumns[1].ColumnName)).Select(g => g.Key);

                        // Count the number of toids selected in GIS.
                        _selectedToidsInGISCount = _toidsSelectedMap.Count();
                        goto case 1;
                    case 1:
                        // Get the unique incids selected in GIS (ordered so that the filter
                        // is sorted in incid order). Use the nullable Field<string?> overload
                        // so that DBNull values (e.g. newly created features with no INCID)
                        // don't throw InvalidCastException, and filter those null keys out.
                        _incidsSelectedMap = _gisSelection.AsEnumerable()
                            .GroupBy(r => r.Field<string>(_gisIDColumns[0].ColumnName))
                            .Select(g => g.Key)
                            .Where(s => s != null)
                            .OrderBy(s => s);

                        // Count the number of incids selected in GIS.
                        _selectedIncidsInGISCount = _incidsSelectedMap.Count();
                        break;
                }

                // Update the database Incid selection only if required.
                if ((updateIncidSelection) && (_selectedIncidsInGISCount > 0))
                {
                    // Set the Incid selection where clause to match the list of
                    // selected incids (for possible use later).
                    _incidSelectionWhereClause ??= ViewModelWindowMainHelpers.IncidSelectionToWhereClause(
                            IncidPageSize, IncidTable.incidColumn.Ordinal, IncidTable, _incidsSelectedMap);

                    // Update the database Incid selection to the Incids selected in the map.
                    GisToDbSelection();
                }
            }
            else
            {
                // Clear the sekection.
                if (updateIncidSelection)
                {
                    _incidSelection = null;
                    _incidSelectionWhereClause = null;

                    // Reset filter when no map features selected.
                    _incidPageRowNoMax = -1;
                }
            }
        }

        /// <summary>
        /// Set the database Incid selection based on the Incids selected in the map.
        /// </summary>
        private void GisToDbSelection()
        {
            _incidSelection = NewIncidSelectionTable();
            foreach (string s in _incidsSelectedMap)
                _incidSelection.Rows.Add([s]);
        }

        #endregion Selection Analysis

        #region Selection Tables

        /// <summary>
        /// Creates a new DataTable to hold the Incid selection with the appropriate schema.
        /// </summary>
        /// <returns>A new DataTable with the schema for Incid selection.</returns>
        private DataTable NewIncidSelectionTable()
        {
            DataTable outTable = new();
            outTable.Columns.Add(new DataColumn(IncidTable.incidColumn.ColumnName, IncidTable.incidColumn.DataType));
            outTable.DefaultView.Sort = IncidTable.incidColumn.ColumnName;
            return outTable;
        }

        #endregion Selection Tables

        #region Filter Management

        /// <summary>
        /// Updates the current filter state and moves the selection to the appropriate incid row
        /// based on the current filtering and splitting conditions.
        /// </summary>
        /// <remarks>This method should be called when the filter state changes or when a new incid is
        /// created during a split operation. The method determines the correct incid row to select
        /// based on whether filtering is enabled and whether a split is in progress.</remarks>
        /// <returns>A task that represents the asynchronous operation.</returns>
        private async Task SetFilterAsync()
        {
            try
            {
                // If filtered, and there are selected incids in the map or not connected to GIS
                // or in OSMM Review mode.
                if (IsFiltered && (((_selectedIncidsInGISCount > 0) || (_gisApp == null)) || IsOsmmReviewMode))
                    // If currently splitting a feature then go to the last incid
                    // in the filter (which will be the new incid).
                    if (_splitting)
                    {
                        // Move to the last incid in the selection.
                        await MoveIncidCurrentRowIndexAsync(IsFiltered ? _incidSelection.Rows.Count : _incidRowCount);
                    }
                    else
                    {
                        // Move to the first incid in the selection.
                        await MoveIncidCurrentRowIndexAsync(1);
                    }
            }
            catch { }
        }

        #endregion Filter Management

        #region Incid Row Count

        /// <summary>
        /// Counts the rows in the Incid table.
        /// </summary>
        /// <param name="recount">if set to <c>true</c> [recount].</param>
        /// <returns>The number of rows in the Incid table.</returns>
        public int IncidRowCount(bool recount)
        {
            // Don't execute if required dependencies not yet initialized.
            // Check individual dependencies rather than _initialised flag to allow
            // this method to work during initial startup when called from InitializeToolPaneAsync.
            if (_hluDS == null || _db == null || _recIDs == null)
                return -1;

            if (recount || (_incidRowCount <= 0))
            {
                try
                {
                    _incidRowCount = Convert.ToInt32(_db.ExecuteScalar(String.Format(
                        "SELECT COUNT(*) FROM {0} WHERE {1} LIKE {2}",
                        _db.QualifyTableName(_hluDS.incid.TableName),
                        _db.QuoteIdentifier(_hluDS.incid.incidColumn.ColumnName),
                        _db.QuoteValue(_recIDs.SiteID + ":%")),
                        _db.Connection.ConnectionTimeout, CommandType.Text));

                    // Refresh the status fields
                    RefreshStatus();
                }
                catch { return -1; }
            }
            return _incidRowCount;
        }

        #endregion Incid Row Count

        #region New Row

        /// <summary>
        /// Initiates all the necessary actions when moving to another incid row.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        private async Task NewIncidCurrentRowAsync()
        {
            try
            {
                // Determine if we can move
                bool canMove = false;
                if (!IsFiltered)
                {
                    // If not filtered then seek to the current row index in the incid table and set
                    // the current row.
                    int newRowIndex = SeekIncid(_incidCurrentRowIndex);
                    if ((canMove = newRowIndex != -1 && newRowIndex < _hluDS.incid.Count))
                        _incidCurrentRow = _hluDS.incid[newRowIndex];
                }
                else
                {
                    // If filtered then seek to the current row index in the selection table and set
                    // the current row based on the incid value in the selection table.
                    if ((canMove = (_incidCurrentRowIndex != -1) &&
                        (_incidCurrentRowIndex <= _incidSelection.Rows.Count)))
                        _incidCurrentRow = await SeekIncidFiltered(_incidCurrentRowIndex);
                }

                // If we can move to a new record then retrieve the values for the new record and
                // update the form.
                if (canMove)
                {
                    // Flag that the current record has not been changed yet so that the
                    // apply button does not appear.
                    Changed = false;

                    // Reset the area and length measures so that they get recalculated later.
                    _incidArea = -1;
                    _incidLength = -1;

                    // Clear the habitat type.
                    HabitatType = null;
                    OnPropertyChanged(nameof(HabitatType));

                    if (_incidCurrentRow != null)
                    {
                        // Clone the current row to use to check for changes later
                        CloneIncidCurrentRow();

                        // Get the incid table values
                        IncidCurrentRowDerivedValuesRetrieve();

                        // Get the incid child rows
                        GetIncidChildRows(IncidCurrentRow);

                        // If there are any OSMM Updates for this incid then store the values.
                        if (_incidOSMMUpdatesRows.Length > 0)
                        {
                            _incidOSMMUpdatesOSMMXref = _incidOSMMUpdatesRows[0].osmm_xref_id;
                            _incidOSMMUpdatesProcessFlag = _incidOSMMUpdatesRows[0].process_flag;
                            _incidOSMMUpdatesSpatialFlag = _incidOSMMUpdatesRows[0].Isspatial_flagNull() ? null : _incidOSMMUpdatesRows[0].spatial_flag;
                            _incidOSMMUpdatesChangeFlag = _incidOSMMUpdatesRows[0].Ischange_flagNull() ? null : _incidOSMMUpdatesRows[0].change_flag;
                            _incidOSMMUpdatesStatus = _incidOSMMUpdatesRows[0].status;
                        }
                        else
                        {
                            _incidOSMMUpdatesOSMMXref = 0;
                            _incidOSMMUpdatesProcessFlag = 0;
                            _incidOSMMUpdatesSpatialFlag = null;
                            _incidOSMMUpdatesChangeFlag = null;
                            _incidOSMMUpdatesStatus = null;
                        }

                        // If auto select of features on change of incid is enabled.
                        if (_autoSelectOnGis && IsNotBulkMode && !_filteredByMap)
                        {
                            // Select the current incid record on the Map.
                            await SelectOnMapAsync(false);
                        }

                        // Count the number of toids and fragments for the current incid
                        // selected in the GIS and in the database.
                        CountCurrentIncidFrags();
                    }
                    else
                    {
                        // No database record was retrieved � clear the form so that
                        // stale values from the previous record are not displayed.
                        // ClearForm() uses fresh detached DataRows so IsDirty is
                        // never triggered.
                        ClearForm();
                    }

                    OnPropertyChanged(nameof(IncidCurrentRow));

                    // Refresh all statuses, headers and fields
                    RefreshStatus();
                    RefreshHeader();
                    RefreshOSMMUpdate();
                    RefreshHabitatTab();
                    RefreshIHSTab();
                    RefreshPriorityTab();
                    RefreshDetailsTab();
                    RefreshSource1();
                    RefreshSource2();
                    RefreshSource3();
                    RefreshHistory();
                }

                // Always notify the row index so the navigation counter stays
                // in sync even when the seek fails or no record was retrieved.
                OnPropertyChanged(nameof(IncidCurrentRowIndex));
                OnPropertyChanged(nameof(OSMMIncidCurrentRowIndex));

                // Update the editing control state
                CheckEditingControlState();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"NewIncidCurrentRowAsync error: {ex.Message}");

                // Re-throw so MoveIncidCurrentRowIndexAsync can handle/report it.
                throw;
            }
        }

        #endregion New Row

        #region Helper Methods

        /// <summary>
        /// Replaces any string or date delimiters with connection type specific
        /// versions and qualifies any table names.
        /// </summary>
        /// <param name="sqlcmd">The SQL command string.</param>
        /// <returns>The SQL command string with replaced qualifiers.</returns>
        internal String ReplaceStringQualifiers(String sqlcmd)
        {
            // Check if a table name (delimited by '[]' characters) is found
            // in the sql command.
            int i1 = 0;
            int i2 = 0;
            String start = String.Empty;
            String end = String.Empty;

            while ((i1 != -1) && (i2 != -1))
            {
                i1 = sqlcmd.IndexOf('[', i2);
                if (i1 != -1)
                {
                    i2 = sqlcmd.IndexOf(']', i1 + 1);
                    if (i2 != -1)
                    {
                        // Strip out the table name.
                        string table = sqlcmd.Substring(i1 + 1, i2 - i1 - 1);

                        // Split the table name from the rest of the sql command.
                        if (i1 == 0)
                            start = String.Empty;
                        else
                            start = sqlcmd.Substring(0, i1);

                        if (i2 == sqlcmd.Length - 1)
                            end = String.Empty;
                        else
                            end = sqlcmd.Substring(i2 + 1);

                        // Replace the table name with a qualified table name.
                        sqlcmd = start + _db.QualifyTableName(table) + end;

                        // Reposition the last index.
                        i2 = sqlcmd.Length - end.Length;
                    }
                }
            }

            // Check if any strings are found (delimited by single quotes)
            // in the sql command.
            i1 = 0;
            i2 = 0;

            while ((i1 != -1) && (i2 != -1))
            {
                i1 = sqlcmd.IndexOf('\'', i2);
                if (i1 != -1)
                {
                    i2 = sqlcmd.IndexOf('\'', i1 + 1);
                    if (i2 != -1)
                    {
                        // Strip out the text string.
                        string text = sqlcmd.Substring(i1 + 1, i2 - i1 - 1);

                        // Split the text string from the rest of the sql command.
                        if (i1 == 0)
                            start = String.Empty;
                        else
                            start = sqlcmd.Substring(0, i1);

                        if (i2 == sqlcmd.Length - 1)
                            end = String.Empty;
                        else
                            end = sqlcmd.Substring(i2 + 1);

                        // Replace any wild characters found in the text.
                        if (start.TrimEnd().EndsWith(" LIKE"))
                        {
                            text = text.Replace("_", _db.WildcardSingleMatch);
                            text = text.Replace("%", _db.WildcardManyMatch);
                        }

                        // Replace the text delimiters with the correct delimiters.
                        sqlcmd = start + _db.QuoteValue(text) + end;

                        // Reposition the last index.
                        i2 = sqlcmd.Length - end.Length;
                    }
                }
            }

            // Check if any dates are found (delimited by '#' characters)
            // in the sql command.
            i1 = 0;
            i2 = 0;

            while ((i1 != -1) && (i2 != -1))
            {
                i1 = sqlcmd.IndexOf('#', i2);
                if (i1 != -1)
                {
                    i2 = sqlcmd.IndexOf('#', i1 + 1);
                    if (i2 != -1)
                    {
                        // Strip out the date string.
                        DateTime dt;
                        if (DateTime.TryParse(sqlcmd.AsSpan(i1 + 1, i2 - i1 - 1), out dt))
                        {
                            // Split the date string from the rest of the sql command.
                            if (i1 == 0)
                                start = String.Empty;
                            else
                                start = sqlcmd.Substring(0, i1);

                            if (i2 == sqlcmd.Length - 1)
                                end = String.Empty;
                            else
                                end = sqlcmd.Substring(i2 + 1);

                            // Replace the date delimiters with the correct delimiters.
                            sqlcmd = start + _db.QuoteValue(dt) + end;

                            // Reposition the last index.
                            i2 = sqlcmd.Length - end.Length;
                        }
                    }
                }
            }
            return sqlcmd;
        }

        #endregion Helper Methods

        #endregion Methods
    }
}