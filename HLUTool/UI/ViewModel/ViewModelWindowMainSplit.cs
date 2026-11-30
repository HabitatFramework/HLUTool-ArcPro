// HLUTool is used to view and maintain habitat and land use GIS data.
// Copyright © 2011 Hampshire Biodiversity Information Centre
// Copyright © 2013 Thames Valley Environmental Records Centre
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

using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Editing;
using HLU.Data;
using HLU.Data.Connection;
using HLU.Data.Model;
using HLU.Enums;
using HLU.Exceptions;
using HLU.GISApplication;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using MessageBox = ArcGIS.Desktop.Framework.Dialogs.MessageBox;

namespace HLU.UI.ViewModel
{
    /// <summary>
    /// Contains methods for performing logical and physical splits of GIS features.
    /// </summary>
    internal class ViewModelWindowMainSplit
    {
        #region Fields

        private ViewModelWindowMain _viewModelMain;

        #endregion Fields

        #region Constructor

        public ViewModelWindowMainSplit(ViewModelWindowMain viewModelMain)
        {
            _viewModelMain = viewModelMain;
        }

        #endregion Constructor

        #region Logical Split

        /// <summary>
        /// There must be either more than one feature in the selection that share the same incid,
        /// but *not* the same toid or fragid, or there must be only one feature in the selection.
        /// </summary>
        /// <returns>
        /// A task that represents the asynchronous operation. The task result contains a boolean
        /// value indicating whether the logical split was successful.
        /// </returns>
        internal async Task<bool> LogicalSplitAsync()
        {
            // Check the selection meets the criteria for a logical split (shouldn't be possible to reach here otherwise).

            // Check there is a selection.
            if ((_viewModelMain.GisSelection == null) || (_viewModelMain.GisSelection.Rows.Count == 0))
            {
                // Show warning message
                _viewModelMain.ShowWarning("Cannot logically split: Nothing is selected on the map.", MessageCategory.Split);

                return false;
            }

            // Check all selected features exist in the database.
            if (!_viewModelMain.CheckSelectedFrags(false))
            {
                // Show warning message
                _viewModelMain.ShowWarning("Cannot logically split: One or more selected map features missing from database.",
                    MessageCategory.Split);

                return false;
            }

            // Check there is only one incid selected.
            if (_viewModelMain.SelectedIncidsInGISCount != 1)
            {
                // Show warning message
                _viewModelMain.ShowWarning("Cannot logically split: Map selection set contains features belonging to more than one INCID.",
                    MessageCategory.Split);

                return false;
            }

            // Check if there is more than one incid selected but for the same toid and fragment.
            if ((_viewModelMain.GisSelection.Rows.Count > 1) && ((_viewModelMain.SelectedToidsInGISCount <= 1) && (_viewModelMain.SelectedFragsInGISCount <= 1)))
            {
                // Show warning message
                _viewModelMain.ShowWarning("Cannot logically split: Map selection contains invalid set of features.",
                    MessageCategory.Split);

                return false;
            }

            // Check if selected feature is the only one pertaining to its incid.
            if (_viewModelMain.GisSelection.Rows.Count == 1)
            {
                // Create a count query to determine how many features exist for the current incid.
                String cntSQL = String.Format(
                    "SELECT COUNT(*) FROM {0} WHERE {1} = {2}",
                    _viewModelMain.DataBase.QualifyTableName(_viewModelMain.GisMMTable.TableName),
                    _viewModelMain.DataBase.QuoteIdentifier(_viewModelMain.GisLayerType switch
                    {
                        HluGeometryTypes.Line => _viewModelMain.HluDataset.incid_mm_lines.incidColumn.ColumnName,
                        HluGeometryTypes.Point => _viewModelMain.HluDataset.incid_mm_points.incidColumn.ColumnName,
                        _ => _viewModelMain.HluDataset.incid_mm_polygons.incidColumn.ColumnName
                    }),
                    _viewModelMain.DataBase.QuoteValue(_viewModelMain.Incid));

                // Execute the count query.
                int featCount = Convert.ToInt32(_viewModelMain.DataBase.ExecuteScalar(
                    cntSQL,
                    _viewModelMain.DataBase.Connection.ConnectionTimeout,
                    CommandType.Text));

                // If only one feature exists for the current incid then abort the split.
                if (featCount < 2)
                {
                    // Show warning message
                    _viewModelMain.ShowWarning($"Cannot logically split: Feature selected in map is the only" +
                        " feature corresponding to INCID '{_viewModelMain.Incid}'", MessageCategory.Split);

                    return false;
                }
            }

            // All features in selection share same incid, but *not* toid and fragid.
            return await PerformLogicalSplitAsync();
        }

        /// <summary>
        /// Performs a logical split operation on the currently selected feature in the GIS layer.
        /// </summary>
        /// <remarks>This method attempts to split the selected feature into two logical entities by
        /// creating a new  identifier (INCID) and updating the GIS layer and its associated database records
        /// accordingly. The operation ensures that the selected feature is not the only one associated with the
        /// current INCID before proceeding. If the operation is successful, the GIS layer and database are updated,
        /// and the application state is synchronized with the changes. The method handles database transactions to
        /// ensure atomicity and rolls back changes in case of an error. It also updates history records to reflect the
        /// changes made during the split.</remarks>
        /// <returns><see langword="true"/> if the logical split operation completes successfully; otherwise, <see
        /// langword="false"/>.</returns>
        private async Task<bool> PerformLogicalSplitAsync()
        {
            _viewModelMain.ChangeCursor(Cursors.Wait, "Splitting record ...");
            bool success = true;

            // Check if a transaction is already started.
            bool startTransaction = _viewModelMain.DataBase.Transaction == null;

            // Begin a transaction if not already started.
            if (startTransaction)
                _viewModelMain.DataBase.BeginTransaction(true, IsolationLevel.ReadCommitted);

            // Start a GIS edit operation.
            EditOperation editOperation = new()
            {
                Name = "Logical Split GIS Features"
            };

            // Flag the GIS edit as not executed yet.
            bool gisExecuted = false;

            try
            {
                // Fractions of a second can cause rounding differences when
                // comparing DateTime fields later in some databases.
                DateTime currDtTm = DateTime.Now;
                DateTime nowDtTm = new(
                    currDtTm.Year,
                    currDtTm.Month,
                    currDtTm.Day,
                    currDtTm.Hour,
                    currDtTm.Minute,
                    currDtTm.Second,
                    DateTimeKind.Local);

                // The incid modified columns (i.e. last modified user and date)
                // should be updated for the active incid.
                _viewModelMain.ViewModelUpdate.UpdateIncidModifiedColumns(_viewModelMain.Incid, nowDtTm);

                // Create new incid by cloning the current one.
                string msg;
                if (!CloneCurrentIncid(false, out msg))
                    throw new Exception(msg);

                string newIncid = _viewModelMain.RecIDs.CurrentIncid;

                // Prepare the history columns for the split operation.
                // This adds an additional history request column that maps "modified_fragid"
                // to the source GIS field "fragid" using the delimiter mechanism.
                string mmFragidColName = _viewModelMain.GisLayerType switch
                {
                    HluGeometryTypes.Line => _viewModelMain.HluDataset.incid_mm_lines.fragidColumn.ColumnName,
                    HluGeometryTypes.Point => _viewModelMain.HluDataset.incid_mm_points.fragidColumn.ColumnName,
                    _ => _viewModelMain.HluDataset.incid_mm_polygons.fragidColumn.ColumnName
                };
                DataColumn[] historyColumns =
                    [
                        .. _viewModelMain.HistoryColumns,
                        new(
                        _viewModelMain.HluDataset.history.modified_fragidColumn.ColumnName.Replace(
                        mmFragidColName,
                        String.Empty) +
                        ArcProApp.HistoryAdditionalFieldsDelimiter +
                        mmFragidColName,
                        _viewModelMain.HluDataset.history.modified_fragidColumn.DataType)
                    ];

                // Update the GIS layer and retrieve the history of changes made.
                // This queues the GIS edits into the provided EditOperation but does not execute it.
                DataTable historyTable = await _viewModelMain.GISApplication.SplitFeaturesLogicallyAsync(
                    _viewModelMain.Incid,
                    newIncid,
                    historyColumns,
                    editOperation);

                // If an error occurred when collecting history or
                // if no history rows were collected then throw an exception.
                if ((historyTable == null) || (historyTable.Rows.Count == 0))
                    throw new Exception("Failed to update GIS layer.");

                // Create a shadow copy of the GIS map-match rows for the current incid.
                DataTable mmTable = _viewModelMain.GisMMTable;

                // Get the map-match rows for the selected GIS features.
                List<List<SqlFilterCondition>> mmWhereClause = ViewModelWindowMainHelpers.GisSelectionToWhereClause(
                    _viewModelMain.GisSelection.Select(),
                    _viewModelMain.GisIDColumnOrdinals,
                    ViewModelWindowMain.IncidPageSize,
                    mmTable);
                switch (_viewModelMain.GisLayerType)
                {
                    case HluGeometryTypes.Line:
                        {
                            var t = _viewModelMain.HluDataset.incid_mm_lines;
                            _viewModelMain.GetIncidMMLineRows(mmWhereClause, ref t);
                            break;
                        }
                    case HluGeometryTypes.Point:
                        {
                            var t = _viewModelMain.HluDataset.incid_mm_points;
                            _viewModelMain.GetIncidMMPointRows(mmWhereClause, ref t);
                            break;
                        }
                    default:
                        {
                            var t = _viewModelMain.HluDataset.incid_mm_polygons;
                            _viewModelMain.GetIncidMMPolygonRows(mmWhereClause, ref t);
                            break;
                        }
                }

                // Resolve the incid, toid and fragid column names for the active geometry type.
                string incidColName = _viewModelMain.GisLayerType switch
                {
                    HluGeometryTypes.Line => _viewModelMain.HluDataset.incid_mm_lines.incidColumn.ColumnName,
                    HluGeometryTypes.Point => _viewModelMain.HluDataset.incid_mm_points.incidColumn.ColumnName,
                    _ => _viewModelMain.HluDataset.incid_mm_polygons.incidColumn.ColumnName
                };
                string fragidColName = _viewModelMain.GisLayerType switch
                {
                    HluGeometryTypes.Line => _viewModelMain.HluDataset.incid_mm_lines.fragidColumn.ColumnName,
                    HluGeometryTypes.Point => _viewModelMain.HluDataset.incid_mm_points.fragidColumn.ColumnName,
                    _ => _viewModelMain.HluDataset.incid_mm_polygons.fragidColumn.ColumnName
                };
                string toidColName = _viewModelMain.GisLayerType switch
                {
                    HluGeometryTypes.Line => _viewModelMain.HluDataset.incid_mm_lines.toidColumn.ColumnName,
                    HluGeometryTypes.Point => _viewModelMain.HluDataset.incid_mm_points.toidColumn.ColumnName,
                    _ => _viewModelMain.HluDataset.incid_mm_polygons.toidColumn.ColumnName
                };

                // Set the history table primary key to incid + fragid only.
                // toid is intentionally excluded: it is nullable for all geometry types
                // and incid + fragid together uniquely identify every feature.
                historyTable.PrimaryKey = [.. historyTable.Columns.Cast<DataColumn>()
                    .Where(c => c.ColumnName == incidColName || c.ColumnName == fragidColName)];

                // Loop through the shadow copy of the map-match rows and update
                // the fragid and incid where necessary.

                // Collect old→new key mappings so that existing history rows can be
                // updated to reflect the new (incid, toid, fragid) values.  This
                // replicates the ON UPDATE CASCADE that previously existed on the
                // FK from history → incid_mm_polygons (and the other mm tables).
                List<(string oldIncid, string toid, string oldFragid, string newFragid)> splitKeyMappings = [];

                foreach (DataRow r in mmTable.Rows)
                {
                    // If the feature in GIS belongs to the current incid then update the
                    // fragid and incid.
                    if ((string)r[incidColName] == _viewModelMain.Incid)
                    {
                        // Get the key values in the same order as the history table primary key columns.
                        object[] historyKeyValues = [.. historyTable.PrimaryKey.Select(pkCol => r[pkCol.ColumnName])];

                        // Get the matching history row for the GIS feature.
                        DataRow historyRow = historyTable.Rows.Find(historyKeyValues);

                        // If the GIS feature cannot be matched to a history row then abort with a useful message.
                        if (historyRow == null)
                        {
                            string keyText = string.Join(", ", historyTable.PrimaryKey.Select(c =>
                                $"{c.ColumnName}={r[c.ColumnName]}"));

                            throw new HLUToolException($"Failed to match GIS history row for split feature. Key: {keyText}");
                        }

                        string newFragid = historyRow.Field<string>(
                            _viewModelMain.HluDataset.history.modified_fragidColumn.ColumnName);

                        // Record the old key before overwriting so history can be updated.
                        // Use `as string` to safely handle DBNull when toid is null.
                        splitKeyMappings.Add((
                            (string)r[incidColName],
                            r[toidColName] as string,
                            (string)r[fragidColName],
                            newFragid));

                        // Update the fragid and incid from the history row.
                        r[fragidColName] = newFragid;
                        r[incidColName] = newIncid;
                    }
                }

                // Update the shadow copy of the map-match table.
                int updateCount = _viewModelMain.GisLayerType switch
                {
                    HluGeometryTypes.Line => _viewModelMain.HluTableAdapterManager.incid_mm_linesTableAdapter?.Update(
                        _viewModelMain.HluDataset.incid_mm_lines) ?? -1,
                    HluGeometryTypes.Point => _viewModelMain.HluTableAdapterManager.incid_mm_pointsTableAdapter?.Update(
                        _viewModelMain.HluDataset.incid_mm_points) ?? -1,
                    _ => _viewModelMain.HluTableAdapterManager.incid_mm_polygonsTableAdapter?.Update(
                        _viewModelMain.HluDataset.incid_mm_polygons) ?? -1
                };
                if (updateCount == -1)
                    throw new Exception($"Failed to update table [{mmTable.TableName}].");

                // Update existing history rows whose (incid, toid, fragid) key has changed,
                // replacing the ON UPDATE CASCADE that was removed from the database FK.
                UpdateHistoryForLogicalSplit(newIncid, splitKeyMappings);

                // Create the fixed values dictionary for history writing.
                Dictionary<int, string> fixedValues = new()
                {
                    { _viewModelMain.HluDataset.history.incidColumn.Ordinal, newIncid }
                };

                // Rename the incid column in the history table to modified_incid
                historyTable.Columns[_viewModelMain.HluDataset.history.incidColumn.ColumnName].ColumnName =
                    _viewModelMain.HluDataset.history.modified_incidColumn.ColumnName;

                // Write the history records for the split operation.
                ViewModelWindowMainHistory vmHist = new(_viewModelMain);
                vmHist.HistoryWrite(fixedValues, historyTable, Operations.LogicalSplit, nowDtTm);

                // Execute the GIS edit operation.
                bool executed = await editOperation.ExecuteAsync();
                if (!executed)
                {
                    string details = editOperation.ErrorMessage;
                    if (String.IsNullOrWhiteSpace(details))
                        details = "No additional details were provided by the edit operation.";

                    throw new HLUToolException($"Failed to update GIS layer. {details}");
                }

                // Save edits to clear the pending edit state
                bool saved = await Project.Current.SaveEditsAsync();
                if (!saved)
                    throw new HLUToolException("GIS edits were applied but could not be saved.");

                // Flag the GIS edit as complete.
                gisExecuted = true;

                // Commit the transaction if started here.
                if (startTransaction)
                {
                    _viewModelMain.DataBase.CommitTransaction();
                    _viewModelMain.HluDataset.AcceptChanges();
                }
            }
            catch (Exception ex)
            {
                // Rollback the transaction on error.
                if (startTransaction)
                    _viewModelMain.DataBase.RollbackTransaction();
                success = false;

                // Ensure any queued but unexecuted GIS edits are discarded.
                if (!gisExecuted)
                {
                    try
                    {
                        editOperation.Abort();
                    }
                    catch
                    {
                        // Ignore abort failures.
                    }
                }

                // Get the SQL error message (if it is one) or the exception message.
                string exMessage = DbBase.GetSqlErrorMessage(ex);

                // Show error message
                MessageBox.Show("Split operation failed. The error message returned was:\n\n" +
                    exMessage, "HLU Split Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (success)
                {
                    // Re-count the incid records in the database.
                    _viewModelMain.IncidRowCount(true);

                    // Reset the incid and map selections but don't move
                    // to the first incid in the database.
                    await _viewModelMain.ClearFilterAsync(false);

                    // Synch with the GIS selection.
                    // Force the Incid table to be refilled because it has been
                    // updated directly in the database rather than via the
                    // local copy.
                    _viewModelMain.RefillIncidTable = true;

                    // Get the GIS layer selection again.
                    await _viewModelMain.GetMapSelectionAsync(false);
                }

                // Reset the cursor back to normal.
                _viewModelMain.ChangeCursor(Cursors.Arrow);
            }

            return success;
        }

        #endregion Logical Split

        #region Physical Split

        /// <summary>
        /// There must be more than one feature in the selection that share the same incid, toid and fragid.
        /// </summary>
        /// <returns>A </returns>
        /// A task that represents the asynchronous operation. The task result contains a boolean
        /// value indicating whether the physical split was successful.
        /// </returns>
        internal async Task<bool> PhysicalSplitAsync()
        {
            // Check there is a selection.
            if ((_viewModelMain.GisSelection == null) || (_viewModelMain.GisSelection.Rows.Count == 0))
            {
                // Show warning message
                _viewModelMain.ShowWarning("Cannot physically split: Nothing is selected on the map.", MessageCategory.Split);

                return false;
            }
            // Check all selected features exist in the database.
            else if (!_viewModelMain.CheckSelectedFrags(true))
            {
                // Show warning message
                _viewModelMain.ShowWarning("Cannot physically split: One or more selected map features missing from database.", MessageCategory.Split);

                return false;
            }

            // Check the selection meets the criteria for a physical split.
            if ((_viewModelMain.GisSelection.Rows.Count > 1) && (_viewModelMain.SelectedIncidsInGISCount == 1) &&
                (_viewModelMain.SelectedToidsInGISCount == 1) && (_viewModelMain.SelectedFragsInGISCount == 1))
            {
                // All features in selection share same incid, toid and fragid.
                return await PerformPhysicalSplitAsync();
            }
            else
            {
                // Show warning message
                _viewModelMain.ShowWarning("Cannot physically split: Map selection set contains features belonging to more than one INCID, Toid or Fragment.", MessageCategory.Split);

                return false;
            }
        }

        /// <summary>
        /// Performs a physical split operation on the selected GIS feature, updating the database and GIS layers
        /// accordingly.
        /// </summary>
        /// <remarks>This method handles the splitting of a GIS feature into multiple parts, updates the
        /// database with the new features, and maintains a history of the operation. It ensures transactional
        /// integrity by using a database transaction, rolling back changes in case of an error. The method also
        /// synchronizes the application state with the updated GIS data.</remarks>
        /// <returns>A task that represents the asynchronous operation. The task result contains a boolean
        /// value indicating whether the physical split was successful.</returns>
        private async Task<bool> PerformPhysicalSplitAsync()
        {
            _viewModelMain.ChangeCursor(Cursors.Wait, "Splitting features ...");
            bool success = true;

            // Check if a transaction is already started.
            bool startTransaction = _viewModelMain.DataBase.Transaction == null;

            // Begin a transaction if not already started.
            if (startTransaction)
                _viewModelMain.DataBase.BeginTransaction(true, IsolationLevel.ReadCommitted);

            // Start a GIS edit operation.
            EditOperation editOperation = new()
            {
                Name = "Physical Split GIS Features"
            };

            // Flag the GIS edit as not executed yet.
            bool gisExecuted = false;

            try
            {
                // Fractions of a second can cause rounding differences when
                // comparing DateTime fields later in some databases.
                DateTime currDtTm = DateTime.Now;
                DateTime nowDtTm = new(currDtTm.Year, currDtTm.Month, currDtTm.Day, currDtTm.Hour, currDtTm.Minute, currDtTm.Second, DateTimeKind.Local);

                // find the last used fragid for the selected incid
                string lastFragID = _viewModelMain.RecIDs.MaxFragmentId(_viewModelMain.Incid);

                // Skip all but one of the GIS select criteria as they are all the same in the case of a physical split anyway
                int skipCount = _viewModelMain.GisSelection.Rows.Count - 1;

                // get a filter from the GIS selection
                List<List<SqlFilterCondition>> featuresFilter = ViewModelWindowMainHelpers.GisSelectionToWhereClause(
                    [.. _viewModelMain.GisSelection.AsEnumerable().Skip(skipCount)], _viewModelMain.GisIDColumnOrdinals,
                    ViewModelWindowMain.IncidPageSize, _viewModelMain.GisMMTable);

                if (featuresFilter.Count != 1)
                    throw new Exception("Error finding features in database.");

                // Find the current fragid for the selected toid (there should be only one)
                string currentFragmentID = _viewModelMain.FragsSelectedMap.ElementAt(0);

                // Update the GIS layer and collect new features resulting from split.
                // This queues the GIS edits into the provided EditOperation but does not execute it.
                DataTable newFeatures = await _viewModelMain.GISApplication.SplitFeaturesPhysicallyAsync(currentFragmentID,
                    lastFragID, featuresFilter[0],
                    [.. _viewModelMain.GisMMTable.Columns.Cast<DataColumn>().Where(c =>
                        c.ColumnName != _viewModelMain.GisMMShapeLengthColumnName &&
                        c.ColumnName != _viewModelMain.GisMMShapeAreaColumnName)],
                    editOperation);

                // If an error occurred when updating the GIS layer or
                // if less than two new features were returned then throw an exception.
                if ((newFeatures == null) || (newFeatures.Rows.Count < 2))
                    throw new Exception("Failed to update GIS layer.");

                // get a where clause for the original split feature
                List<List<SqlFilterCondition>> originalFeatureWhereClause = ViewModelWindowMainHelpers.GisSelectionToWhereClause(
                    [.. _viewModelMain.GisSelection.AsEnumerable().Take(1)], _viewModelMain.GisIDColumnOrdinals,
                    ViewModelWindowMain.IncidPageSize, _viewModelMain.GisMMTable);

                if (originalFeatureWhereClause.Count != 1)
                    throw new Exception("Error finding features in database.");

                // get the attributes of the split feature
                DataTable updTable;
                switch (_viewModelMain.GisLayerType)
                {
                    case HluGeometryTypes.Line:
                        {
                            var t = _viewModelMain.HluDataset.incid_mm_lines;
                            _viewModelMain.GetIncidMMLineRows(originalFeatureWhereClause, ref t);
                            updTable = t;
                            break;
                        }
                    case HluGeometryTypes.Point:
                        {
                            var t = _viewModelMain.HluDataset.incid_mm_points;
                            _viewModelMain.GetIncidMMPointRows(originalFeatureWhereClause, ref t);
                            updTable = t;
                            break;
                        }
                    default:
                        {
                            var t = _viewModelMain.HluDataset.incid_mm_polygons;
                            _viewModelMain.GetIncidMMPolygonRows(originalFeatureWhereClause, ref t);
                            updTable = t;
                            break;
                        }
                }

                // If an error occurred when fetching the original split feature then throw an exception.
                if ((updTable == null) || (updTable.Rows.Count != 1))
                    throw new Exception("Failed to fetch incid_mm_polygon rows.");

                // Rename the geometry columns in newFeatures from the generic history names to
                // shape_length/shape_area so that the UPDATE/INSERT SQL statements below
                // reference the correct column names.
                ViewModelWindowMainHistory vmHist = new(_viewModelMain);
                vmHist.HistoryRenameGeometryPropertyColumns(
                    _viewModelMain.GisMMShapeLengthColumnName,
                    _viewModelMain.GisMMShapeAreaColumnName, ref newFeatures);

                // Remove any generic geometry columns that were not renamed (i.e. have no
                // corresponding column in the target DB table). For lines, geom2 is never
                // renamed because incid_mm_lines has no shape_area column. For points,
                // neither geom1 nor geom2 is renamed.
                if (newFeatures.Columns.Contains(ViewModelWindowMain.HistoryGeometry1ColumnName))
                    newFeatures.Columns.Remove(ViewModelWindowMain.HistoryGeometry1ColumnName);
                if (newFeatures.Columns.Contains(ViewModelWindowMain.HistoryGeometry2ColumnName))
                    newFeatures.Columns.Remove(ViewModelWindowMain.HistoryGeometry2ColumnName);

                // update the original row (only the geometry will have changed, but update all
                // columns to be safe and to keep the local copy in sync with the DB)
                string updateStatement = String.Format("UPDATE {0} SET {1} WHERE {2}",
                    _viewModelMain.DataBase.QualifyTableName(_viewModelMain.GisMMTable.TableName),
                    String.Join(",", [.. newFeatures.Rows[0].ItemArray.Select((i, index) =>
                        new
                        {
                            newFeatures.Columns[index].ColumnName,
                            value = String.IsNullOrEmpty(i.ToString()) ? null : i
                        })
                    .Where(a => !_viewModelMain.GisIDColumns.Any(c => c.ColumnName == a.ColumnName))
                    .Select(a => String.Format("{0} = {1}", _viewModelMain.DataBase.QuoteIdentifier(a.ColumnName),
                        _viewModelMain.DataBase.QuoteValue(a.value)))]),
                    _viewModelMain.DataBase.WhereClause(false, true, true, originalFeatureWhereClause[0]));

                try
                {
                    int rowsAffected = _viewModelMain.DataBase.ExecuteNonQuery(
                        updateStatement,
                        _viewModelMain.DataBase.Connection.ConnectionTimeout,
                        CommandType.Text);

                    if (rowsAffected == -1)
                        throw new Exception(_viewModelMain.DataBase.ErrorMessage);
                }
                catch (Exception ex)
                {
                    throw new Exception($"Failed to update original row in table [{_viewModelMain.GisMMTable.TableName}].", ex);
                }

                // build an insert statement for DB shadow copy of GIS layer
                string insertCommand = String.Format("INSERT INTO {0} ({1}) VALUES (",
                    _viewModelMain.DataBase.QualifyTableName(_viewModelMain.GisMMTable.TableName),
                    String.Join(",", [.. newFeatures.Columns.Cast<DataColumn>().Select(c =>
                    _viewModelMain.DataBase.QuoteIdentifier(c.ColumnName))])) + "{0})";

                // insert new features returned from GIS into DB shadow copy of GIS layer
                for (int i = 1; i < newFeatures.Rows.Count; i++)
                {
                    // Build the insert statement
                    String insertStatement = String.Format(insertCommand, String.Join(",",
                        [.. newFeatures.Rows[i].ItemArray.Select((item, index) =>
                            _viewModelMain.DataBase.QuoteValue(
                                String.IsNullOrEmpty(item.ToString()) ? null : item))]));

                    // Try and execute the insert statement
                    try
                    {
                        int rowsAffected = _viewModelMain.DataBase.ExecuteNonQuery(
                            insertStatement,
                            _viewModelMain.DataBase.Connection.ConnectionTimeout,
                            CommandType.Text);

                        if (rowsAffected == -1)
                            throw new Exception(_viewModelMain.DataBase.ErrorMessage);
                    }
                    catch (Exception ex)
                    {
                        throw new Exception($"Failed to insert new rows into table [{_viewModelMain.GisMMTable.TableName}].", ex);
                    }
                }

                // Write history for all split features (original + new) in one pass.
                // newFeatures already has the correct fragid values for every row, but its
                // geometry columns have been renamed to shape_length/shape_area by the earlier
                // HistoryRenameGeometryPropertyColumns call. Rename them back to the generic
                // HistoryGeometry names on a copy so that HistoryWrite can map them correctly.
                DataTable historyTable = newFeatures.Copy();
                if (_viewModelMain.GisMMShapeLengthColumnName != null &&
                    historyTable.Columns.Contains(_viewModelMain.GisMMShapeLengthColumnName))
                    historyTable.Columns[_viewModelMain.GisMMShapeLengthColumnName].ColumnName = ViewModelWindowMain.HistoryGeometry1ColumnName;
                if (_viewModelMain.GisMMShapeAreaColumnName != null &&
                    historyTable.Columns.Contains(_viewModelMain.GisMMShapeAreaColumnName))
                    historyTable.Columns[_viewModelMain.GisMMShapeAreaColumnName].ColumnName = ViewModelWindowMain.HistoryGeometry2ColumnName;
                vmHist.HistoryWrite(null, historyTable, Operations.PhysicalSplit, nowDtTm);

                // Update the incid modified columns (i.e. last modified user and date).
                _viewModelMain.ViewModelUpdate.UpdateIncidModifiedColumns(_viewModelMain.IncidsSelectedMap.ElementAt(0), nowDtTm);

                // Execute the GIS edit operation.
                bool executed = await editOperation.ExecuteAsync();
                if (!executed)
                {
                    string details = editOperation.ErrorMessage;
                    if (String.IsNullOrWhiteSpace(details))
                        details = "No additional details were provided by the edit operation.";

                    throw new HLUToolException($"Failed to update GIS layer. {details}");
                }

                // Save edits to clear the pending edit state
                bool saved = await Project.Current.SaveEditsAsync();
                if (!saved)
                    throw new HLUToolException("GIS edits were applied but could not be saved.");

                // Flag the GIS edit as complete.
                gisExecuted = true;

                // Commit the transaction if started here.
                if (startTransaction)
                {
                    _viewModelMain.DataBase.CommitTransaction();
                    _viewModelMain.HluDataset.AcceptChanges();
                }
            }
            catch (Exception ex)
            {
                // Rollback the transaction on error.
                if (startTransaction)
                    _viewModelMain.DataBase.RollbackTransaction();
                success = false;

                // Ensure any queued but unexecuted GIS edits are discarded.
                if (!gisExecuted)
                {
                    try
                    {
                        editOperation.Abort();
                    }
                    catch
                    {
                        // Ignore abort failures.
                    }
                }

                // Get the SQL error message (if it is one) or the exception message.
                string exMessage = DbBase.GetSqlErrorMessage(ex);

                MessageBox.Show("Split operation failed. The error message returned was:\n\n" +
                    exMessage, "HLU Split Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (success)
                {
                    // Re-count the incid records in the database.
                    _viewModelMain.IncidRowCount(true);

                    // Reset the incid and map selections but don't move
                    // to the first incid in the database.
                    await _viewModelMain.ClearFilterAsync(false);

                    // Synch with the GIS selection.
                    // Force the Incid table to be refilled because it has been
                    // updated directly in the database rather than via the
                    // local copy.
                    _viewModelMain.RefillIncidTable = true;

                    // Get the GIS layer selection again.
                    await _viewModelMain.GetMapSelectionAsync(false);
                }

                // Reset the cursor back to normal.
                _viewModelMain.ChangeCursor(Cursors.Arrow);
            }

            return success;
        }

        #endregion Physical Split

        #region Clone Incid

        /// <summary>
        /// Clones the current incid.
        /// </summary>
        /// <param name="startTransaction">if set to <c>true</c> [start transaction].</param>
        /// <param name="errorMessage">The error message.</param>
        /// <returns></returns>
        /// <exception cref="Exception">
        /// Failed to start a database transaction.
        /// or Failed to update incid table.
        /// or Failed to update incid_ihs_matrix table.
        /// or Failed to update incid_ihs_formation table.
        /// or Failed to update incid_ihs_management table.
        /// or Failed to update incid_ihs_complex table.
        /// or Failed to update incid_secondary table.
        /// or Failed to update incid_bap table.
        /// or Failed to update incid_condition table.
        /// or Failed to update incid_sources table.
        /// or Failed to update incid_osmm_updates table.
        /// </exception>
        private bool CloneCurrentIncid(bool startTransaction, out string errorMessage)
        {
            errorMessage = null;

            // If requested, start a database transaction.
            if (startTransaction && !_viewModelMain.DataBase.BeginTransaction(true, IsolationLevel.ReadCommitted))
                throw new Exception("Failed to start a database transaction.");

            try
            {
                // ---------------------------------------------------------------------
                // Create a local copy of the Incid row.
                // ---------------------------------------------------------------------
                HluDataSet.incidRow newIncidRow = _viewModelMain.IncidTable.NewincidRow();
                for (int i = 0; i < _viewModelMain.IncidTable.Columns.Count; i++)
                    if (!_viewModelMain.IncidCurrentRow.IsNull(i))
                        newIncidRow[i] = _viewModelMain.IncidCurrentRow[i];

                // Get the next number for the new incid.
                string newIncid = _viewModelMain.NextIncid;
                newIncidRow.incid = newIncid;

                // Get current values that are held outside the row and should be cloned
                // from the in-memory UI state.
                newIncidRow.habitat_primary = _viewModelMain.IncidPrimary;
                newIncidRow.habitat_secondaries = _viewModelMain.IncidSecondaryCodesOnly;

                // NOTE: ihs_habitat and ihs_summary are already copied from IncidCurrentRow
                // above and should not be overwritten from cached UI fields.

                // Discard any changes to the Incid table once a copy has been
                // made.
                _viewModelMain.IncidTable.RejectChanges();

                // Update the created and last modified date and user fields.
                // Fractions of a second can cause rounding differences when
                // comparing DateTime fields later in some databases.
                DateTime currDtTm = DateTime.Now;
                DateTime nowDtTm = new(currDtTm.Year, currDtTm.Month, currDtTm.Day, currDtTm.Hour, currDtTm.Minute, currDtTm.Second, DateTimeKind.Local);

                newIncidRow.created_date = nowDtTm;
                newIncidRow.created_user_id = _viewModelMain.UserID;
                newIncidRow.last_modified_date = newIncidRow.created_date;
                newIncidRow.last_modified_user_id = newIncidRow.created_user_id;

                // Add the local copy of the row to the table.
                _viewModelMain.IncidTable.AddincidRow(newIncidRow);

                // Update the table with the new row.
                if (_viewModelMain.HluTableAdapterManager.incidTableAdapter.Update(_viewModelMain.HluDataset.incid) == -1)
                    throw new Exception($"Failed to update table [{_viewModelMain.HluDataset.incid.TableName}].");

                // ---------------------------------------------------------------------
                // Clone IncidIhsMatrix rows
                // ---------------------------------------------------------------------
                if ((_viewModelMain.IncidIhsMatrixRows != null) && (_viewModelMain.IncidIhsMatrixRows.Length > 0))
                {
                    // Copy the values of any IncidIhsMatrix rows rather than
                    // copying the rows themselves so that any pending changes
                    // to the rows can be discarded afterwards.
                    //
                    //HluDataSet.incid_ihs_matrixRow[] ihsMatrixRows =
                    //    _viewModelMain.IncidIhsMatrixRows.Where(r => r != null).ToArray();

                    // Create a local copy of the IncidIhsMatrix rows.
                    List<HluDataSet.incid_ihs_matrixRow> ihsMatrixRows = [];

                    // Copy the column values for each row in the IncidIhsMatrix table.
                    foreach (HluDataSet.incid_ihs_matrixRow row in _viewModelMain.IncidIhsMatrixRows)
                    {
                        if (row != null)
                        {
                            HluDataSet.incid_ihs_matrixRow newIncidIhsMatrixRow = _viewModelMain.IncidIhsMatrixTable.Newincid_ihs_matrixRow();
                            for (int i = 0; i < _viewModelMain.IncidIhsMatrixTable.Columns.Count; i++)
                                if (!row.IsNull(i))
                                    newIncidIhsMatrixRow[i] = row[i];

                            ihsMatrixRows.Add(newIncidIhsMatrixRow);
                        }
                    }

                    // Discard any changes to the IncidIhsMatrix table once a copy has been
                    // made.
                    _viewModelMain.IncidIhsMatrixTable.RejectChanges();

                    // Remove any rows added by the edit that have been discarded but
                    // are still in the rows array.
                    for (int i = 0; i < _viewModelMain.IncidIhsMatrixRows.Length; i++)
                    {
                        if ((_viewModelMain.IncidIhsMatrixRows[i] != null) && (_viewModelMain.IncidIhsMatrixRows[i].incidRow == null))
                        {
                            if (_viewModelMain.IncidIhsMatrixRows[i].RowState != DataRowState.Detached)
                                _viewModelMain.IncidIhsMatrixRows[i].Delete();
                            _viewModelMain.IncidIhsMatrixRows[i] = null;
                        }
                    }

                    // Clone the temporary rows, replacing the original incid with the
                    // new incid.
                    foreach (HluDataSet.incid_ihs_matrixRow row in ihsMatrixRows)
                        _viewModelMain.HluDataset.incid_ihs_matrix.Addincid_ihs_matrixRow(
                            CloneRow<HluDataSet.incid_ihs_matrixRow, HluDataSet.incid_ihs_matrixDataTable>(
                            row, _viewModelMain.HluDataset.incid_ihs_matrix.incidColumn.Ordinal, newIncid));

                    // Update the table with the new rows.
                    if (_viewModelMain.HluTableAdapterManager.incid_ihs_matrixTableAdapter.Update(_viewModelMain.HluDataset.incid_ihs_matrix) == -1)
                        throw new Exception($"Failed to update table [{_viewModelMain.HluDataset.incid_ihs_matrix.TableName}].");
                }

                // ---------------------------------------------------------------------
                // Clone IncidIhsFormation rows
                // ---------------------------------------------------------------------
                if ((_viewModelMain.IncidIhsFormationRows != null) && (_viewModelMain.IncidIhsFormationRows.Length > 0))
                {
                    // Copy the values of any IncidIhsFormation rows rather than
                    // copying the rows themselves so that any pending changes
                    // to the rows can be discarded afterwards.
                    //
                    //HluDataSet.incid_ihs_formationRow[] ihsFormationRows =
                    //    _viewModelMain.IncidIhsFormationRows.Where(r => r != null).ToArray();

                    // Create a local copy of the IncidIhsFormation rows.
                    List<HluDataSet.incid_ihs_formationRow> ihsFormationRows = [];

                    // Copy the column values for each row in the IncidIhsFormation table.
                    foreach (HluDataSet.incid_ihs_formationRow row in _viewModelMain.IncidIhsFormationRows)
                    {
                        if (row != null)
                        {
                            HluDataSet.incid_ihs_formationRow newIncidIhsFormationRow = _viewModelMain.IncidIhsFormationTable.Newincid_ihs_formationRow();
                            for (int i = 0; i < _viewModelMain.IncidIhsFormationTable.Columns.Count; i++)
                                if (!row.IsNull(i))
                                    newIncidIhsFormationRow[i] = row[i];

                            ihsFormationRows.Add(newIncidIhsFormationRow);
                        }
                    }

                    // Discard any changes to the IncidIhsFormation table once a copy has been
                    // made.
                    _viewModelMain.IncidIhsFormationTable.RejectChanges();

                    // Remove any rows added by the edit that have been discarded but
                    // are still in the rows array.
                    for (int i = 0; i < _viewModelMain.IncidIhsFormationRows.Length; i++)
                    {
                        if ((_viewModelMain.IncidIhsFormationRows[i] != null) && (_viewModelMain.IncidIhsFormationRows[i].incidRow == null))
                        {
                            if (_viewModelMain.IncidIhsFormationRows[i].RowState != DataRowState.Detached)
                                _viewModelMain.IncidIhsFormationRows[i].Delete();
                            _viewModelMain.IncidIhsFormationRows[i] = null;
                        }
                    }

                    // Clone the temporary rows, replacing the original incid with the
                    // new incid.
                    foreach (HluDataSet.incid_ihs_formationRow row in ihsFormationRows)
                        _viewModelMain.HluDataset.incid_ihs_formation.Addincid_ihs_formationRow(
                            CloneRow<HluDataSet.incid_ihs_formationRow, HluDataSet.incid_ihs_formationDataTable>(
                            row, _viewModelMain.HluDataset.incid_ihs_formation.incidColumn.Ordinal, newIncid));

                    // Update the table with the new rows.
                    if (_viewModelMain.HluTableAdapterManager.incid_ihs_formationTableAdapter.Update(_viewModelMain.HluDataset.incid_ihs_formation) == -1)
                        throw new Exception($"Failed to update table [{_viewModelMain.HluDataset.incid_ihs_formation.TableName}].");
                }

                // ---------------------------------------------------------------------
                // Clone IncidIhsManagement rows
                // ---------------------------------------------------------------------
                if ((_viewModelMain.IncidIhsManagementRows != null) && (_viewModelMain.IncidIhsManagementRows.Length > 0))
                {
                    // Copy the values of any IncidIhsManagement rows rather than
                    // copying the rows themselves so that any pending changes
                    // to the rows can be discarded afterwards.
                    //
                    //HluDataSet.incid_ihs_managementRow[] ihsManagementRows =
                    //    _viewModelMain.IncidIhsManagementRows.Where(r => r != null).ToArray();

                    // Create a local copy of the IncidIhsManagement rows.
                    List<HluDataSet.incid_ihs_managementRow> ihsManagementRows = [];

                    // Copy the column values for each row in the IncidIhsManagement table.
                    foreach (HluDataSet.incid_ihs_managementRow row in _viewModelMain.IncidIhsManagementRows)
                    {
                        if (row != null)
                        {
                            HluDataSet.incid_ihs_managementRow newIncidIhsManagementRow = _viewModelMain.IncidIhsManagementTable.Newincid_ihs_managementRow();
                            for (int i = 0; i < _viewModelMain.IncidIhsManagementTable.Columns.Count; i++)
                                if (!row.IsNull(i))
                                    newIncidIhsManagementRow[i] = row[i];

                            ihsManagementRows.Add(newIncidIhsManagementRow);
                        }
                    }

                    // Discard any changes to the IncidIhsManagement table once a copy has been
                    // made.
                    _viewModelMain.IncidIhsManagementTable.RejectChanges();

                    // Remove any rows added by the edit that have been discarded but
                    // are still in the rows array.
                    for (int i = 0; i < _viewModelMain.IncidIhsManagementRows.Length; i++)
                    {
                        if ((_viewModelMain.IncidIhsManagementRows[i] != null) && (_viewModelMain.IncidIhsManagementRows[i].incidRow == null))
                        {
                            if (_viewModelMain.IncidIhsManagementRows[i].RowState != DataRowState.Detached)
                                _viewModelMain.IncidIhsManagementRows[i].Delete();
                            _viewModelMain.IncidIhsManagementRows[i] = null;
                        }
                    }

                    // Clone the temporary rows, replacing the original incid with the
                    // new incid.
                    foreach (HluDataSet.incid_ihs_managementRow row in ihsManagementRows)
                        _viewModelMain.HluDataset.incid_ihs_management.Addincid_ihs_managementRow(
                            CloneRow<HluDataSet.incid_ihs_managementRow, HluDataSet.incid_ihs_managementDataTable>(
                            row, _viewModelMain.HluDataset.incid_ihs_management.incidColumn.Ordinal, newIncid));

                    // Update the table with the new rows.
                    if (_viewModelMain.HluTableAdapterManager.incid_ihs_managementTableAdapter.Update(_viewModelMain.HluDataset.incid_ihs_management) == -1)
                        throw new Exception($"Failed to update table [{_viewModelMain.HluDataset.incid_ihs_management.TableName}].");
                }

                // ---------------------------------------------------------------------
                // Clone IncidIhsComplex rows
                // ---------------------------------------------------------------------
                if ((_viewModelMain.IncidIhsComplexRows != null) && (_viewModelMain.IncidIhsComplexRows.Length > 0))
                {
                    // Copy the values of any IncidIhsComplex rows rather than
                    // copying the rows themselves so that any pending changes
                    // to the rows can be discarded afterwards.
                    //
                    //HluDataSet.incid_ihs_complexRow[] ihsComplexRows =
                    //    _viewModelMain.IncidIhsComplexRows.Where(r => r != null).ToArray();

                    // Create a local copy of the IncidIhsComplex rows.
                    List<HluDataSet.incid_ihs_complexRow> ihsComplexRows = [];

                    // Copy the column values for each row in the IncidIhsComplex table.
                    foreach (HluDataSet.incid_ihs_complexRow row in _viewModelMain.IncidIhsComplexRows)
                    {
                        if (row != null)
                        {
                            HluDataSet.incid_ihs_complexRow newIncidIhsComplexRow = _viewModelMain.IncidIhsComplexTable.Newincid_ihs_complexRow();
                            for (int i = 0; i < _viewModelMain.IncidIhsComplexTable.Columns.Count; i++)
                                if (!row.IsNull(i))
                                    newIncidIhsComplexRow[i] = row[i];

                            ihsComplexRows.Add(newIncidIhsComplexRow);
                        }
                    }

                    // Discard any changes to the IncidIhsComplex table once a copy has been
                    // made.
                    _viewModelMain.IncidIhsComplexTable.RejectChanges();

                    // Remove any rows added by the edit that have been discarded but
                    // are still in the rows array.
                    for (int i = 0; i < _viewModelMain.IncidIhsComplexRows.Length; i++)
                    {
                        if ((_viewModelMain.IncidIhsComplexRows[i] != null) && (_viewModelMain.IncidIhsComplexRows[i].incidRow == null))
                        {
                            if (_viewModelMain.IncidIhsComplexRows[i].RowState != DataRowState.Detached)
                                _viewModelMain.IncidIhsComplexRows[i].Delete();
                            _viewModelMain.IncidIhsComplexRows[i] = null;
                        }
                    }

                    // Clone the temporary rows, replacing the original incid with the
                    // new incid.
                    foreach (HluDataSet.incid_ihs_complexRow row in ihsComplexRows)
                        _viewModelMain.HluDataset.incid_ihs_complex.Addincid_ihs_complexRow(
                            CloneRow<HluDataSet.incid_ihs_complexRow, HluDataSet.incid_ihs_complexDataTable>(
                            row, _viewModelMain.HluDataset.incid_ihs_complex.incidColumn.Ordinal, newIncid));

                    // Update the table with the new rows.
                    if (_viewModelMain.HluTableAdapterManager.incid_ihs_complexTableAdapter.Update(_viewModelMain.HluDataset.incid_ihs_complex) == -1)
                        throw new Exception($"Failed to update table [{_viewModelMain.HluDataset.incid_ihs_complex.TableName}].");
                }

                // ---------------------------------------------------------------------
                // Clone IncidSecondary rows
                // ---------------------------------------------------------------------
                if ((_viewModelMain.IncidSecondaryRows != null) && (_viewModelMain.IncidSecondaryRows.Length > 0))
                {
                    // Copy the values of any IncidSecondary rows rather than
                    // copying the rows themselves so that any pending changes
                    // to the rows can be discarded afterwards.

                    // Create a local copy of the IncidSecondary rows.
                    List<HluDataSet.incid_secondaryRow> secondaryRows = [];

                    // Copy the column values for each row in the IncidSources table.
                    foreach (HluDataSet.incid_secondaryRow row in _viewModelMain.IncidSecondaryRows)
                    {
                        if (row != null)
                        {
                            HluDataSet.incid_secondaryRow newIncidSecondaryRow = _viewModelMain.IncidSecondaryTable.Newincid_secondaryRow();
                            for (int i = 0; i < _viewModelMain.IncidSecondaryTable.Columns.Count; i++)
                                if (!row.IsNull(i))
                                    newIncidSecondaryRow[i] = row[i];

                            secondaryRows.Add(newIncidSecondaryRow);
                        }
                    }

                    // Discard any changes to the IncidSecondary table once a copy has been
                    // made.
                    _viewModelMain.IncidSecondaryTable.RejectChanges();

                    // Remove any rows added by the edit that have been discarded but
                    // are still in the rows array.
                    for (int i = 0; i < _viewModelMain.IncidSecondaryRows.Length; i++)
                    {
                        if ((_viewModelMain.IncidSecondaryRows[i] != null) && (_viewModelMain.IncidSecondaryRows[i].incidRow == null))
                        {
                            if (_viewModelMain.IncidSecondaryRows[i].RowState != DataRowState.Detached)
                                _viewModelMain.IncidSecondaryRows[i].Delete();
                            _viewModelMain.IncidSecondaryRows[i] = null;
                        }
                    }

                    // Clone the temporary rows, replacing the original incid with the
                    // new incid.
                    foreach (HluDataSet.incid_secondaryRow row in secondaryRows)
                        _viewModelMain.HluDataset.incid_secondary.Addincid_secondaryRow(
                            CloneRow<HluDataSet.incid_secondaryRow, HluDataSet.incid_secondaryDataTable>(
                            row, _viewModelMain.HluDataset.incid_secondary.incidColumn.Ordinal, newIncid));

                    // Update the table with the new rows.
                    if (_viewModelMain.HluTableAdapterManager.incid_secondaryTableAdapter.Update(_viewModelMain.HluDataset.incid_secondary) == -1)
                        throw new Exception($"Failed to update table [{_viewModelMain.HluDataset.incid_secondary.TableName}].");
                }

                // ---------------------------------------------------------------------
                // Clone IncidBap rows
                // ---------------------------------------------------------------------
                // Copy the values of any IncidBap rows rather than
                // copying the rows themselves so that any pending changes
                // to the rows can be discarded afterwards.

                // Create a local copy of the IncidBap rows.
                List<HluDataSet.incid_bapRow> bapRows = [];

                IEnumerable<BapEnvironment> beAuto = null;
                IEnumerable<BapEnvironment> beUser = null;
                //beAuto = new BapEnvironment[0].AsEnumerable();
                //beUser = new BapEnvironment[0].AsEnumerable();

                // Get a list of the auto BAP rows.
                if (_viewModelMain.IncidBapRowsAuto != null)
                {
                    beAuto = from b in _viewModelMain.IncidBapRowsAuto
                             group b by b.Bap_habitat into habs
                             select habs.First();
                }

                // Get a list of the user BAP rows, removing any duplicate
                // codes already in the auto list as it goes.
                if (_viewModelMain.IncidBapHabitatsUser != null)
                {
                    beUser = from b in _viewModelMain.IncidBapHabitatsUser
                             where !beAuto.Any(a => a.Bap_habitat == b.Bap_habitat)
                             group b by b.Bap_habitat into habs
                             select habs.First();
                }

                // Concatenate the two BAP lists together.
                var currentBapRows = beAuto.Concat(beUser);

                // Iterate through the concatenated BAP list, adding each
                // one to the local BAP table.
                foreach (BapEnvironment be in currentBapRows)
                {
                    HluDataSet.incid_bapRow newRow;
                    // If the row is new get a new bap_id and then add it to
                    // the local copy of rows.
                    if (be.Bap_id == -1)
                    {
                        be.Bap_id = _viewModelMain.RecIDs.NextIncidBapId;
                        be.Incid = _viewModelMain.Incid;
                        newRow = _viewModelMain.IncidBapTable.Newincid_bapRow();

                        newRow.ItemArray = be.ToItemArray();
                        bapRows.Add(newRow);
                    }
                    else
                    {
                        newRow = _viewModelMain.IncidBapTable.Newincid_bapRow();

                        newRow.ItemArray = be.ToItemArray();
                        bapRows.Add(newRow);
                    }
                }

                // Discard any changes to the IncidBapTable table once a copy has been
                // made.
                _viewModelMain.IncidBapTable.RejectChanges();

                // Remove any rows added by the edit that have been discarded but
                // are still in the rows array.
                for (int i = 0; i < _viewModelMain.IncidBapRows.Length; i++)
                {
                    if ((_viewModelMain.IncidBapRows[i] != null) && (_viewModelMain.IncidBapRows[i].incidRow == null))
                    {
                        if (_viewModelMain.IncidBapRows[i].RowState != DataRowState.Detached)
                            _viewModelMain.IncidBapRows[i].Delete();
                        _viewModelMain.IncidBapRows[i] = null;
                    }
                }

                // If there are any local rows ...
                if ((bapRows != null) && (bapRows.Count > 0))
                {
                    // Clone the temporary rows, replacing the original incid with the
                    // new incid.
                    foreach (HluDataSet.incid_bapRow row in bapRows)
                    {
                        _viewModelMain.HluDataset.incid_bap.Addincid_bapRow(
                            CloneRow<HluDataSet.incid_bapRow, HluDataSet.incid_bapDataTable>(
                            row, _viewModelMain.HluDataset.incid_bap.incidColumn.Ordinal, newIncid));
                    }

                    // Update the table with the new rows.
                    if (_viewModelMain.HluTableAdapterManager.incid_bapTableAdapter.Update(_viewModelMain.HluDataset.incid_bap) == -1)
                        throw new Exception($"Failed to update table [{_viewModelMain.HluDataset.incid_bap.TableName}].");
                }

                // ---------------------------------------------------------------------
                // Clone IncidCondition rows
                // ---------------------------------------------------------------------
                if ((_viewModelMain.IncidConditionRows != null) && (_viewModelMain.IncidConditionRows.Length > 0))
                {
                    // Copy the values of any IncidCondition rows rather than
                    // copying the rows themselves so that any pending changes
                    // to the rows can be discarded afterwards.

                    // Create a local copy of the IncidCondition rows.
                    List<HluDataSet.incid_conditionRow> conditionRows = [];

                    // Copy the column values for each row in the IncidSources table.
                    foreach (HluDataSet.incid_conditionRow row in _viewModelMain.IncidConditionRows)
                    {
                        if (row != null)
                        {
                            HluDataSet.incid_conditionRow newIncidConditionRow = _viewModelMain.IncidConditionTable.Newincid_conditionRow();
                            for (int i = 0; i < _viewModelMain.IncidConditionTable.Columns.Count; i++)
                                if (!row.IsNull(i))
                                    newIncidConditionRow[i] = row[i];

                            conditionRows.Add(newIncidConditionRow);
                        }
                    }

                    // Discard any changes to the IncidCondition table once a copy has been
                    // made.
                    _viewModelMain.IncidConditionTable.RejectChanges();

                    // Remove any rows added by the edit that have been discarded but
                    // are still in the rows array.
                    for (int i = 0; i < _viewModelMain.IncidConditionRows.Length; i++)
                    {
                        if ((_viewModelMain.IncidConditionRows[i] != null) && (_viewModelMain.IncidConditionRows[i].incidRow == null))
                        {
                            if (_viewModelMain.IncidConditionRows[i].RowState != DataRowState.Detached)
                                _viewModelMain.IncidConditionRows[i].Delete();
                            _viewModelMain.IncidConditionRows[i] = null;
                        }
                    }

                    // Clone the temporary rows, replacing the original incid with the
                    // new incid.
                    foreach (HluDataSet.incid_conditionRow row in conditionRows)
                        _viewModelMain.HluDataset.incid_condition.Addincid_conditionRow(
                            CloneRow<HluDataSet.incid_conditionRow, HluDataSet.incid_conditionDataTable>(
                            row, _viewModelMain.HluDataset.incid_condition.incidColumn.Ordinal, newIncid));

                    // Update the table with the new rows.
                    if (_viewModelMain.HluTableAdapterManager.incid_conditionTableAdapter.Update(_viewModelMain.HluDataset.incid_condition) == -1)
                        throw new Exception($"Failed to update table [{_viewModelMain.HluDataset.incid_condition.TableName}].");
                }

                // ---------------------------------------------------------------------
                // Clone IncidSources rows
                // ---------------------------------------------------------------------
                if ((_viewModelMain.IncidSourcesRows != null) && (_viewModelMain.IncidSourcesRows.Length > 0))
                {
                    // Copy the values of any IncidSources rows rather than
                    // copying the rows themselves so that any pending changes
                    // to the rows can be discarded afterwards.

                    // Create a local copy of the IncidSources rows.
                    List<HluDataSet.incid_sourcesRow> sourcesRows = [];

                    // Copy the column values for each row in the IncidSources table.
                    foreach (HluDataSet.incid_sourcesRow row in _viewModelMain.IncidSourcesRows)
                    {
                        if (row != null)
                        {
                            HluDataSet.incid_sourcesRow newIncidSourcesRow = _viewModelMain.IncidSourcesTable.Newincid_sourcesRow();
                            for (int i = 0; i < _viewModelMain.IncidSourcesTable.Columns.Count; i++)
                                if (!row.IsNull(i))
                                    newIncidSourcesRow[i] = row[i];

                            sourcesRows.Add(newIncidSourcesRow);
                        }
                    }

                    // Discard any changes to the IncidSources table once a copy has been
                    // made.
                    _viewModelMain.IncidSourcesTable.RejectChanges();

                    // Remove any rows added by the edit that have been discarded but
                    // are still in the rows array.
                    for (int i = 0; i < _viewModelMain.IncidSourcesRows.Length; i++)
                    {
                        if ((_viewModelMain.IncidSourcesRows[i] != null) && (_viewModelMain.IncidSourcesRows[i].incidRow == null))
                        {
                            if (_viewModelMain.IncidSourcesRows[i].RowState != DataRowState.Detached)
                                _viewModelMain.IncidSourcesRows[i].Delete();
                            _viewModelMain.IncidSourcesRows[i] = null;
                        }
                    }

                    // Clone the temporary rows, replacing the original incid with the
                    // new incid.
                    foreach (HluDataSet.incid_sourcesRow row in sourcesRows)
                        _viewModelMain.HluDataset.incid_sources.Addincid_sourcesRow(
                            CloneRow<HluDataSet.incid_sourcesRow, HluDataSet.incid_sourcesDataTable>(
                            row, _viewModelMain.HluDataset.incid_sources.incidColumn.Ordinal, newIncid));

                    // Update the table with the new rows.
                    if (_viewModelMain.HluTableAdapterManager.incid_sourcesTableAdapter.Update(_viewModelMain.HluDataset.incid_sources) == -1)
                        throw new Exception($"Failed to update table [{_viewModelMain.HluDataset.incid_sources.TableName}].");
                }

                // ---------------------------------------------------------------------
                // Clone IncidOSMMUpdates rows
                // ---------------------------------------------------------------------
                if ((_viewModelMain.IncidOSMMUpdatesRows != null) && (_viewModelMain.IncidOSMMUpdatesRows.Length > 0))
                {
                    // Copy the values of any IncidOSMMUpdates rows rather than
                    // copying the rows themselves so that any pending changes
                    // to the rows can be discarded afterwards.
                    //

                    // Create a local copy of the IncidOSMMUpdates rows.
                    List<HluDataSet.incid_osmm_updatesRow> OSMMUpdatesRows = [];

                    // Copy the column values for each row in the IncidOSMMUpdates table.
                    foreach (HluDataSet.incid_osmm_updatesRow row in _viewModelMain.IncidOSMMUpdatesRows)
                    {
                        if (row != null)
                        {
                            HluDataSet.incid_osmm_updatesRow newIncidOSMMUpdatesRow = _viewModelMain.IncidOSMMUpdatesTable.Newincid_osmm_updatesRow();
                            for (int i = 0; i < _viewModelMain.IncidOSMMUpdatesTable.Columns.Count; i++)
                                if (!row.IsNull(i))
                                    newIncidOSMMUpdatesRow[i] = row[i];

                            OSMMUpdatesRows.Add(newIncidOSMMUpdatesRow);
                        }
                    }

                    // Discard any changes to the IncidOSMMUpdates table once a copy has been
                    // made.
                    _viewModelMain.IncidOSMMUpdatesTable.RejectChanges();

                    // Remove any rows added by the edit that have been discarded but
                    // are still in the rows array.
                    for (int i = 0; i < _viewModelMain.IncidOSMMUpdatesRows.Length; i++)
                    {
                        if ((_viewModelMain.IncidOSMMUpdatesRows[i] != null) && (_viewModelMain.IncidOSMMUpdatesRows[i].incidRow == null))
                        {
                            if (_viewModelMain.IncidOSMMUpdatesRows[i].RowState != DataRowState.Detached)
                                _viewModelMain.IncidOSMMUpdatesRows[i].Delete();
                            _viewModelMain.IncidOSMMUpdatesRows[i] = null;
                        }
                    }

                    // Clone the temporary rows, replacing the original incid with the
                    // new incid.
                    foreach (HluDataSet.incid_osmm_updatesRow row in OSMMUpdatesRows)
                        _viewModelMain.HluDataset.incid_osmm_updates.Addincid_osmm_updatesRow(
                            CloneRow<HluDataSet.incid_osmm_updatesRow, HluDataSet.incid_osmm_updatesDataTable>(
                            row, _viewModelMain.HluDataset.incid_osmm_updates.incidColumn.Ordinal, newIncid));

                    // Update the table with the new rows.
                    if (_viewModelMain.HluTableAdapterManager.incid_osmm_updatesTableAdapter.Update(_viewModelMain.HluDataset.incid_osmm_updates) == -1)
                        throw new Exception($"Failed to update table [{_viewModelMain.HluDataset.incid_osmm_updates.TableName}].");
                }

                // Commit the transaction if one was started.
                if (startTransaction)
                    _viewModelMain.DataBase.CommitTransaction();

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;

                // If a transaction was started, roll it back.
                if (startTransaction)
                    _viewModelMain.DataBase.RollbackTransaction();

                return false;
            }
        }

        /// <summary>
        /// Clones a DataRow of type R from a DataTable of type T, replacing the value in the specified column.
        /// </summary>
        /// <typeparam name="R">The type of the DataRow to be cloned.</typeparam>
        /// <typeparam name="T">The type of the DataTable containing the DataRow.</typeparam>
        /// <param name="row">The DataRow to be cloned.</param>
        /// <param name="incidColumnOrdinal">The ordinal position of the column to be updated.</param>
        /// <param name="incid">The new value for the incid column.</param>
        /// <returns>The cloned DataRow with the updated incid value.</returns>
        private R CloneRow<R, T>(R row, int incidColumnOrdinal, string incid)
            where R : DataRow
            where T : DataTable
        {
            if (row == null)
                return null;
            T table = (T)((R)row).Table;
            R newRow = (R)table.NewRow();
            if ((table.PrimaryKey == null) || (table.PrimaryKey.Length != 1))
                return null;
            int pkOrdinal = table.PrimaryKey[0].Ordinal;
            if (table.Columns[pkOrdinal].DataType != typeof(Int32))
                return null;
            for (int i = 0; i < table.Columns.Count; i++)
            {
                if (i == incidColumnOrdinal)
                    newRow[i] = incid;
                else if (i == pkOrdinal)
                    newRow[i] = _viewModelMain.RecIDs.NextID<T>(-1, table, pkOrdinal);
                else if (!row.IsNull(i))
                    newRow[i] = row[i];
            }
            return newRow;
        }

        #endregion Clone Incid

        #region History Cascade Replacement

        /// <summary>
        /// Updates existing history rows whose (incid, toid, fragid) key changed during a logical
        /// split, replicating the behaviour that was previously provided by the ON UPDATE CASCADE
        /// foreign key from the <c>history</c> table to the <c>incid_mm_*</c> tables.
        /// </summary>
        /// <param name="newIncid">The new INCID that the split features have been assigned to.</param>
        /// <param name="keyMappings">Old-to-new (incid, toid, fragid) mappings collected while
        /// updating the in-memory map-match rows.</param>
        private void UpdateHistoryForLogicalSplit(
            string newIncid,
            List<(string oldIncid, string toid, string oldFragid, string newFragid)> keyMappings)
        {
            if (String.IsNullOrWhiteSpace(newIncid))
                return;
            if (keyMappings == null || keyMappings.Count == 0)
                return;

            string histTable = _viewModelMain.DataBase.QualifyTableName(_viewModelMain.HluDataset.history.TableName);
            string incidCol = _viewModelMain.DataBase.QuoteIdentifier(_viewModelMain.HluDataset.history.incidColumn.ColumnName);
            string toidCol = _viewModelMain.DataBase.QuoteIdentifier(_viewModelMain.HluDataset.history.toidColumn.ColumnName);
            string fragidCol = _viewModelMain.DataBase.QuoteIdentifier(_viewModelMain.HluDataset.history.fragidColumn.ColumnName);

            foreach (var (oldIncid, toid, oldFragid, newFragid) in keyMappings)
            {
                // Build the toid condition using IS NULL when the value is null, because
                // `toid = NULL` is always false in SQL (NULL comparisons require IS NULL).
                string toidCondition = toid != null
                    ? $"{toidCol} = {_viewModelMain.DataBase.QuoteValue(toid)}"
                    : $"{toidCol} IS NULL";

                string updateStatement = String.Format(
                    "UPDATE {0} SET {1} = {2}, {3} = {4} WHERE {1} = {5} AND {6} AND {3} = {7}",
                    histTable,
                    incidCol, _viewModelMain.DataBase.QuoteValue(newIncid),
                    fragidCol, _viewModelMain.DataBase.QuoteValue(newFragid),
                    _viewModelMain.DataBase.QuoteValue(oldIncid),
                    toidCondition,
                    _viewModelMain.DataBase.QuoteValue(oldFragid));

                try
                {
                    int rowsAffected = _viewModelMain.DataBase.ExecuteNonQuery(
                        updateStatement,
                        _viewModelMain.DataBase.Connection.ConnectionTimeout,
                        CommandType.Text);

                    if (rowsAffected == -1)
                        throw new Exception(_viewModelMain.DataBase.ErrorMessage);
                }
                catch (Exception ex)
                {
                    throw new Exception(
                        $"Failed to update history rows for logical split in table [{_viewModelMain.HluDataset.history.TableName}].", ex);
                }
            }
        }

        #endregion History Cascade Replacement

        #region Update IncidBap Row

        /// <summary>
        /// Writes the values from a BapEnvironment object bound to the BAP data grids into the corresponding incid_bap DataRow.
        /// </summary>
        /// <param name="be">BapEnvironment object bound to data grid on form.</param>
        /// <returns>Updated incid_bap row, or null if no corresponding row was found.</returns>
        private HluDataSet.incid_bapRow UpdateIncidBapRow(BapEnvironment be)
        {
            // Find the corresponding incid_bap row.
            var q = _viewModelMain.IncidBapRows.Where(r => r.RowState != DataRowState.Deleted && r.bap_id == be.Bap_id);

            // If exactly one row was found, update it with the values from the BapEnvironment object.
            if (q.Count() == 1)
            {
                if (!be.IsValid())
                    return null;
                HluDataSet.incid_bapRow oldRow = q.ElementAt(0);
                object[] itemArray = be.ToItemArray();
                for (int i = 0; i < itemArray.Length; i++)
                    oldRow[i] = itemArray[i];
                return oldRow;
            }
            return null;
        }

        #endregion Update IncidBap Row
    }
}