using PEPlugin;
using PEPlugin.Pmd;
using PEPlugin.Pmx;

namespace PmxAgentBridge.Core
{
    public static class ModelSync
    {
        /// <summary>
        /// Executes the mandatory PmxEditor mutation synchronization sequence on the UI thread:
        /// 1. Connector.Pmx.Update(...)
        /// 2. Connector.Form.UpdateList(...)
        /// 3. Connector.View.PmxView.UpdateModel*()
        /// 4. Connector.View.PmxView.UpdateView()
        /// </summary>
        public static void Commit(
            IPEConnector conn,
            IPXPmx pmx,
            PmxUpdateObject updateObj = PmxUpdateObject.All,
            int[] indices = null,
            UpdateObject listObj = UpdateObject.All,
            ModelRefreshKind viewRefresh = ModelRefreshKind.All)
        {
            if (conn == null || pmx == null)
                return;

            // 1. Commit to PmxForm (records a single Undo step unless LockUndo is active)
            if (updateObj != PmxUpdateObject.None)
            {
                if (indices != null && indices.Length > 0)
                    conn.Pmx.Update(pmx, updateObj, indices);
                else if (updateObj != PmxUpdateObject.All)
                    conn.Pmx.Update(pmx, updateObj, -1);
                else
                    conn.Pmx.Update(pmx);
            }

            // 2. Refresh MainForm UI lists
            if (listObj != UpdateObject.None && conn.Form != null)
            {
                conn.Form.UpdateList(listObj);
            }

            // 3. Refresh Direct3D9 GPU buffers & repaint
            RefreshView(conn, viewRefresh, indices);
        }

        public static void RefreshView(
            IPEConnector conn,
            ModelRefreshKind viewRefresh = ModelRefreshKind.All,
            int[] materialIndices = null)
        {
            var pmxView = conn?.View?.PmxView;
            if (pmxView == null)
                return;

            switch (viewRefresh)
            {
                case ModelRefreshKind.None:
                    break;
                case ModelRefreshKind.Vertex:
                    pmxView.UpdateModel_Vertex();
                    break;
                case ModelRefreshKind.Weight:
                    pmxView.UpdateModel_Weight();
                    break;
                case ModelRefreshKind.Bone:
                    pmxView.UpdateModel_Bone();
                    break;
                case ModelRefreshKind.Body:
                    pmxView.UpdateModel_Body();
                    break;
                case ModelRefreshKind.Joint:
                    pmxView.UpdateModel_Joint();
                    break;
                case ModelRefreshKind.Material:
                    if (materialIndices != null && materialIndices.Length > 0 && materialIndices.Length <= 8)
                    {
                        for (int i = 0; i < materialIndices.Length; i++)
                        {
                            if (materialIndices[i] >= 0)
                                pmxView.UpdateModel_Material(materialIndices[i]);
                        }
                    }
                    else
                    {
                        pmxView.UpdateModel();
                    }
                    break;
                case ModelRefreshKind.All:
                default:
                    pmxView.UpdateModel();
                    break;
            }

            pmxView.UpdateView();
        }

        public static void RefreshListAndView(
            IPEConnector conn,
            UpdateObject listObj = UpdateObject.All,
            ModelRefreshKind viewRefresh = ModelRefreshKind.All)
        {
            if (conn == null) return;
            if (listObj != UpdateObject.None && conn.Form != null)
                conn.Form.UpdateList(listObj);
            RefreshView(conn, viewRefresh);
        }
    }
}
